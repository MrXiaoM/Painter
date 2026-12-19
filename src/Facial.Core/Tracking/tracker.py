"""本机采集进程。标准输入是逐行控制指令，标准输出只传同帧的元数据和 BGR。"""
import argparse
import contextlib
import json
import math
import os
from pathlib import Path
import queue
import struct
import sys
import threading
import time

import cv2
import mediapipe as mp
import numpy as np


class Camera:
    """持续取走驱动队列的帧。推理繁忙时覆盖未领取的帧，不积压。"""
    def __init__(self, capture):
        self.capture = capture
        self.ready = threading.Condition()
        self.pending = None
        self.stopped = False
        self.thread = threading.Thread(target=self._read, daemon=True)
        self.thread.start()

    def _read(self):
        try:
            while not self.stopped:
                ok, frame = self.capture.read()
                if not ok:
                    break
                with self.ready:
                    self.pending = frame, time.perf_counter()
                    self.ready.notify()
        finally:
            self.capture.release()
            with self.ready:
                self.stopped = True
                self.ready.notify_all()

    def latest(self):
        with self.ready:
            self.ready.wait_for(lambda: self.pending is not None or self.stopped, timeout=6)
            if self.pending is None:
                raise RuntimeError('摄像头无画面，请检查设备编号、占用与隐私权限。')
            item, self.pending = self.pending, None
            return item

    def close(self):
        self.stopped = True
        self.thread.join(timeout=1)


def model():
    vision = mp.tasks.vision
    data = Path(__file__).with_name('face_landmarker.task').read_bytes()
    options = vision.FaceLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_buffer=data),
        running_mode=vision.RunningMode.VIDEO, num_faces=1,
        output_face_blendshapes=True, output_facial_transformation_matrixes=True,
        min_tracking_confidence=.5, min_face_presence_confidence=.5)
    return vision.FaceLandmarker.create_from_options(options)


def parameters(result, width, height):
    # 模型的 Right 是演员本人的右，未镜像画面中对应画面左侧。
    scores = {item.category_name: float(item.score) for item in result.face_blendshapes[0]}
    s = lambda name: scores.get(name, 0.)
    mean = lambda name: (s(name + 'Right') + s(name + 'Left')) / 2
    brow = lambda side: s('browInnerUp') + s('browOuterUp' + side) - s('browDown' + side)
    # 抬眉头和挑眉尾的整体高度可能相同，保留二者的差值驱动眉形。
    slope = lambda side: s('browInnerUp') - s('browOuterUp' + side) - .65 * s('browDown' + side)
    m = result.facial_transformation_matrixes[0]
    yaw = math.atan2(m[0, 2], m[2, 2]) / .63
    pitch = math.atan2(-m[1, 2], math.hypot(m[0, 2], m[2, 2])) / .55
    roll = math.atan2(-m[1, 0], m[0, 0]) / .60
    gaze = s('eyeLookInRight') + s('eyeLookOutLeft') - s('eyeLookInLeft') - s('eyeLookOutRight')
    # 笑着说话时开颌分数可能接近零。用双眼外角间距归一化内唇缝，
    # 按实际像素计算，避免手选框的宽高比改变张口量。侧脸时降低几何项的权重。
    points = result.face_landmarks[0]
    def distance(a, b):
        return math.hypot((points[a].x - points[b].x) * width, (points[a].y - points[b].y) * height)
    gap = distance(13, 14) / max(1., distance(33, 263))
    opening = max(0., gap - .024) * 2.95 * max(.5, 1 - .25 * yaw * yaw)
    jaw = (s('jawOpen') - .035 - .35 * s('mouthClose')) * 1.65
    pose = dict(Yaw=yaw, Pitch=pitch, Roll=roll, BlinkL=(s('eyeBlinkRight') - .085) * 1.36,
                BlinkR=(s('eyeBlinkLeft') - .085) * 1.36, BrowL=brow('Right'), BrowR=brow('Left'),
                BrowSlopeL=slope('Right'), BrowSlopeR=slope('Left'), Jaw=max(jaw, opening),
                Smile=(mean('mouthSmile') - mean('mouthFrown')) * 1.32,
                Round=max(s('mouthPucker'), s('mouthFunnel')) * 1.3,
                LookX=gaze, LookY=(mean('eyeLookDown') - mean('eyeLookUp')) * 1.6)
    return {k: max(0 if k in ('Jaw', 'Round', 'BlinkL', 'BlinkR') else -1, min(1, v))
            for k, v in pose.items()}


def analyze(detector, frame, roi, timestamp):
    h, w = frame.shape[:2]
    x, y, rw, rh = roi
    x0, y0 = int(x * w), int(y * h)
    x1, y1 = min(w, round((x + rw) * w)), min(h, round((y + rh) * h))
    area = frame[y0:y1, x0:x1]
    rgb = cv2.cvtColor(area, cv2.COLOR_BGR2RGB)
    sample = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
    result = detector.detect_for_video(sample, timestamp)
    if not result.face_landmarks:
        return None, None
    landmarks = result.face_landmarks[0]
    xs = [p.x for p in landmarks]
    ys = [p.y for p in landmarks]
    left, right = max(0., min(xs)), min(1., max(xs))
    top, bottom = max(0., min(ys)), min(1., max(ys))
    if left >= right or top >= bottom:
        return None, None
    box = [(x0 + left * (x1 - x0)) / w, (y0 + top * (y1 - y0)) / h,
           (right - left) * (x1 - x0) / w, (bottom - top) * (y1 - y0) / h]
    return parameters(result, x1 - x0, y1 - y0), box


class FaceSearch:
    """锁定后每帧只推理一次。全图失跟时轮换重叠的小视野，手选范围绝不外扩。"""
    full = (0., 0., 1., 1.)
    centers = ((.5, .46), (.28, .43), (.72, .43), (.5, .66),
               (.15, .49), (.85, .49), (.5, .26), (.32, .65), (.68, .65))

    def __init__(self, region):
        self.region = tuple(region)
        self.active = self.region
        self.misses = 0
        self.probe = 0
        self.stamp = -1

    def local(self, frame):
        h, w = frame.shape[:2]
        side = min(w, h) * .55
        rw, rh = side / w, side / h
        x, y = self.centers[self.probe % len(self.centers)]
        self.probe += 1
        return (max(0., min(1 - rw, x - rw / 2)), max(0., min(1 - rh, y - rh / 2)), rw, rh)

    def detect(self, detector, frame, timestamp):
        self.stamp = max(self.stamp + 1, timestamp)
        pose, box = analyze(detector, frame, self.active, self.stamp)
        if box is not None:
            self.misses = 0
            return pose, box
        if self.region != self.full:
            return None, None
        self.misses += 1
        # 探测每次至多多跑一个区域。小视野丢失后优先回到全图。
        retry_full = self.active != self.full
        self.active = self.full
        if not retry_full and self.misses % 3 != 1:
            return None, None
        candidate = self.full if retry_full else self.local(frame)
        self.stamp += 1
        pose, box = analyze(detector, frame, candidate, self.stamp)
        if box is not None:
            self.active = candidate
            self.misses = 0
        return pose, box


def fit(frame, limit):
    h, w = frame.shape[:2]
    ratio = limit / max(h, w)
    if ratio < 1:
        return cv2.resize(frame, (max(1, round(w * ratio)), max(1, round(h * ratio))),
                          interpolation=cv2.INTER_LINEAR)
    return np.ascontiguousarray(frame)


def send(header, frame):
    stream = sys.stdout.buffer
    payload = json.dumps(header, allow_nan=False, separators=(',', ':')).encode()
    stream.write(struct.pack('<I', len(payload)))
    stream.write(payload)
    if frame is not None:
        stream.write(memoryview(frame).cast('B'))
    stream.flush()


def commands(inbox):
    # 用低层读取，避免后台线程在解释器退出时持有标准输入缓冲锁。
    buf = b''
    while data := os.read(0, 4096):
        buf += data
        while b'\n' in buf:
            line, buf = buf.split(b'\n', 1)
            inbox.put(json.loads(line))
    inbox.put({'Stop': True})


def run(args):
    cv2.setNumThreads(1)
    camera = args.camera is not None
    if not camera and not Path(args.video).is_file():
        raise FileNotFoundError('请选择本地视频。')
    inbox = queue.SimpleQueue()
    threading.Thread(target=commands, args=(inbox,), daemon=True).start()
    with contextlib.ExitStack() as stack:
        detector = model()
        stack.callback(lambda: detector.close())
        if camera:
            cap = cv2.VideoCapture(args.camera, cv2.CAP_DSHOW if os.name == 'nt' else cv2.CAP_ANY)
            if not cap.isOpened() and os.name == 'nt':
                cap.release()
                cap = cv2.VideoCapture(args.camera)
        else:
            cap = cv2.VideoCapture(args.video)
        if not cap.isOpened():
            cap.release()
            raise RuntimeError('无法打开摄像头，请检查编号和权限。' if camera else '无法打开视频，请检查格式和文件。')
        if camera:
            cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
            cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
            cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
            source = Camera(cap)
            stack.callback(source.close)
        else:
            stack.callback(cap.release)
        fps = 30. if camera else cap.get(cv2.CAP_PROP_FPS)
        if not 1 <= fps <= 240:
            fps = 30.
        count = 0 if camera else max(0, int(cap.get(cv2.CAP_PROP_FRAME_COUNT)))
        roi = FaceSearch.full
        search = FaceSearch(roi)
        index = revision = sent = 0
        paused = False
        redraw = False
        reset = False
        origin = None
        camera_start = None
        while True:
            while not inbox.empty():
                cmd = inbox.get()
                if cmd.get('Stop'):
                    return
                if 'Pause' in cmd and not camera:
                    paused = cmd['Pause']
                    origin = None
                if 'Region' in cmd:
                    roi = cmd['Region']
                    revision = cmd['Revision']
                    if paused and index > 0 and not redraw:
                        index -= 1
                        cap.set(cv2.CAP_PROP_POS_FRAMES, index)
                        redraw = True
                    reset = True
                if 'Seek' in cmd and count:
                    index = min(count - 1, int(cmd['Seek'] * count))
                    if not cap.set(cv2.CAP_PROP_POS_FRAMES, index):
                        raise RuntimeError('视频解码器不支持跳转。')
                    revision = cmd['Revision']
                    origin = None
                    redraw = True
                    reset = True
            if paused and not redraw:
                time.sleep(.01)
                continue
            if reset:
                previous, detector = detector, model()
                previous.close()
                search = FaceSearch(roi)
                reset = False
                origin = None
            if camera:
                frame, acquired = source.latest()
                # 读线程可能在初始化完成前已取得画面。换选区时也沿用同一个采集时钟。
                if camera_start is None:
                    camera_start = acquired
                position = acquired - camera_start
            else:
                if not args.batch and origin is not None:
                    ahead = origin + index / fps - time.perf_counter()
                    if ahead > .002:
                        time.sleep(min(.008, ahead))
                        continue
                    if ahead < -1 / fps:
                        if not cap.grab():
                            break
                        index += 1
                        continue
                ok, frame = cap.read()
                if not ok:
                    if not sent:
                        raise RuntimeError('视频没有可解码的画面。')
                    break
                acquired = time.perf_counter()
                position = index / fps
                index += 1
            redraw = False
            frame = fit(frame, args.size)
            before = time.perf_counter()
            pose, box = search.detect(detector, frame, round(position * 1000))
            now = time.perf_counter()
            h, w = frame.shape[:2]
            header = dict(Width=w, Height=h, Time=position, Duration=count / fps, Revision=revision,
                          Face=pose, Box=box, InferenceMs=(now - before) * 1000,
                          CaptureMs=(now - acquired) * 1000)
            send(header, None if args.batch else frame)
            sent += 1
            if origin is None and not camera:
                origin = now - position
            if args.limit and sent >= args.limit:
                break


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument('--camera', type=int)
    group.add_argument('--video')
    parser.add_argument('--size', type=int, default=720)
    parser.add_argument('--batch', action='store_true')
    parser.add_argument('--limit', type=int, default=0)
    try:
        run(parser.parse_args())
    except BrokenPipeError:
        pass
    except Exception as exc:
        print(str(exc), file=sys.stderr, flush=True)
        sys.exit(1)
