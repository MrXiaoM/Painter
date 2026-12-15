using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Painter.Views;

namespace Painter;

public sealed class App : Application
{
    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(uint processId);

    [STAThread]
    public static int Main(string[] args)
    {
        if (!CommandLine.IsWindowCommand(args))
        {
            AttachConsole(uint.MaxValue);
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        try
        {
            return CommandLine.Run(args, Open);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.GetBaseException().Message, "Painter");
            return 1;
        }
    }

    static int Open(string? file)
    {
        var app = new App();
        var studio = new Studio();
        if (file != null)
        {
            studio.Loaded += async (_, _) =>
            {
                try
                {
                    await studio.OpenProjectAsync(file);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    MessageBox.Show(studio, ex.Message, "打开失败");
                }
            };
        }
        return app.Run(studio);
    }
}
