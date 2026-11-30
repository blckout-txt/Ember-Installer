namespace EmberInstaller;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute(nameof(Views.ConnectPage), typeof(Views.ConnectPage));
        Routing.RegisterRoute(nameof(Views.TaskPage), typeof(Views.TaskPage));
    }
}
