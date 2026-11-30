using System;
using Windows.UI.Xaml;
class WindowCreatedApp : Application
{
    private bool created;
    protected override void OnWindowCreated(WindowCreatedEventArgs args)
    {
        if (created || args.Window == null || !ReferenceEquals(args.Window, Window.Current))
            throw new Exception("WindowCreated did not deliver Window.Current exactly once");
        base.OnWindowCreated(args);
        created = true;
    }
    protected override void OnLaunched(Windows.ApplicationModel.Activation.LaunchActivatedEventArgs args)
    {
        if (!created) throw new Exception("Launch preceded WindowCreated");
        var window = Window.Current;
        if (window.Dispatcher == null || !ReferenceEquals(window.Dispatcher, window.CoreWindow.Dispatcher))
            throw new Exception("Window and CoreWindow must share the view dispatcher");
        // Content's dispatcher answers on other threads, as Hitman GO reads its
        // page's from a Unity thread before the view thread ever has.
        var content = new Windows.UI.Xaml.Controls.Grid();
        window.Content = content;
        Windows.UI.Core.CoreDispatcher seen = null;
        var reader = new System.Threading.Thread(() => seen = content.Dispatcher);
        reader.Start();
        reader.Join();
        if (!ReferenceEquals(seen, window.Dispatcher))
            throw new Exception("Content's dispatcher is not the view's on another thread");
        Console.WriteLine("PASS: window created before launch");
        Exit();
    }
    [STAThread]
    static void Main() { Application.Start(p => new WindowCreatedApp()); }
}
