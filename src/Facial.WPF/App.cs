using System.Windows;
using Facial.Views;

namespace Facial;

public sealed class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        var app = new App();
        app.Run(new Studio(args.FirstOrDefault()));
    }
}
