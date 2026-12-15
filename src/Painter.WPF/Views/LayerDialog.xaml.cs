using System.Windows;

namespace Painter.Views;

public partial class LayerDialog : Window
{
    internal string LayerName => NameBox.Text.Trim();
    internal double LayerOpacity => Amount.Value / 100;

    internal LayerDialog(string name, double opacity, bool rename)
    {
        InitializeComponent();
        Title = rename ? "重命名图层" : "更改图层透明度";
        NameBox.Text = name;
        Amount.Value = Math.Round(opacity * 100);
        RenamePanel.Visibility = rename ? Visibility.Visible : Visibility.Collapsed;
        OpacityPanel.Visibility = rename ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) =>
        {
            if (rename)
            {
                NameBox.Focus();
                NameBox.SelectAll();
            }
            else
            {
                Amount.Focus();
            }
        };
    }

    void Accept(object sender, RoutedEventArgs e)
    {
        if (RenamePanel.IsVisible && LayerName.Length == 0)
        {
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
