using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Facial.Views;

internal sealed class BindingDialog : Window
{
    readonly ComboBox[] fields;
    readonly CheckBox brows = new() { Content = "眉毛显示在刘海上方", Margin = new Thickness(2, 0, 0, 8) };
    public Part[] Parts => fields.Select(b => (Part)b.SelectedItem).ToArray();
    public bool BrowsOnTop => brows.IsChecked == true;

    public BindingDialog(Avatar avatar)
    {
        Title = "部件绑定";
        Width = 420;
        Height = 540;
        MinWidth = 330;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new DockPanel { Margin = new Thickness(14) };
        Content = panel;
        var hint = new TextBlock
        {
            Text = "按画面左右绑定。眼白作遮罩，上睫和眼褶选同侧眼，下眼线选下睑，虹膜、描边和高光选眼珠。闭眼、笑眼、单眨各用独立画材。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 10)
        };
        DockPanel.SetDock(hint, Dock.Top);
        panel.Children.Add(hint);
        brows.IsChecked = avatar.Rig.BrowsOnTop;
        DockPanel.SetDock(brows, Dock.Top);
        panel.Children.Add(brows);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var rows = new StackPanel();
        var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(scroll);
        fields = new ComboBox[avatar.Book.Nodes.Count];
        foreach (int i in avatar.Book.TopFirst)
        {
            var node = avatar.Book.Nodes[i];
            bool hidden = !node.Visible;
            var row = new DockPanel { Margin = new Thickness(3) };
            fields[i] = new ComboBox { Width = 123, ItemsSource = node.Hair == null ? Enum.GetValues<Part>() :
                new[] { Part.头部, Part.前发, Part.后发 }, SelectedItem = avatar.Rig.Parts[i], IsEnabled = !node.Paper };
            DockPanel.SetDock(fields[i], Dock.Right);
            row.Children.Add(fields[i]);
            row.Children.Add(new TextBlock
            {
                Text = $"{i}   {node.Name}{(hidden ? "（隐藏）" : node.Hair != null ? "（发束）" : "")}",
                VerticalAlignment = VerticalAlignment.Center, Foreground = hidden ? Brushes.Gray : Brushes.Black,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            rows.Children.Add(row);
        }
        Button Add(string name)
        {
            var button = new Button { Content = name, MinWidth = 76, Margin = new Thickness(4, 10, 0, 0), Padding = new Thickness(6, 4, 6, 4) };
            buttons.Children.Add(button);
            return button;
        }
        Add("还原工程绑定").Click += (_, _) =>
        {
            brows.IsChecked = avatar.Book.Skeleton.BrowsOnTop;
            for (int i = 0; i < fields.Length; i++) fields[i].SelectedItem = avatar.Book.Nodes[i].Role;
        };
        var ok = Add("确定");
        ok.IsDefault = true;
        ok.Click += (_, _) => DialogResult = true;
        Add("取消").IsCancel = true;
    }
}
