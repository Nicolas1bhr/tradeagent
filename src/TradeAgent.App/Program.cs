using Avalonia;

namespace TradeAgent.App;

static class Program
{
    /// <summary>
    /// THE APP'S ENTRY. One exception to opening the window: started with the cell web helper's argument
    /// (<see cref="Core.WindowsCellEgress.Verb"/>) — by the app itself, through Windows' permission prompt — it is the one fixed elevated helper and
    /// nothing else: exactly that argument alone places the cells' egress rule and exits; anything beside it is refused. It touches nothing
    /// before this line, so the elevated process creates nothing in the owner's home.
    ///
    /// <para><b>The service's cgroup is claimed before the window (<c>U-linux-cell-claim</c>).</b> <see cref="Core.AttemptCgroups.ForThisProcess"/>
    /// proves that the cgroup <c>Delegate=yes</c> gave the service holds no process but this one, and moves this one into <c>supervisor/</c>. That
    /// proof holds only before this process has started anything, and the toolkit starts processes as its platform comes up: Avalonia's own D-Bus
    /// connection autolaunches a session bus (dbus-launch, dbus-daemon) where the unit has none, and its accessibility bridge then starts the
    /// accessibility bus. Claimed later, in <c>AppHost.StartAsync</c>, those were the root's "other processes", and no cell could ever start on
    /// such a host. Claimed here, whatever starts after it is born in <c>supervisor/</c> beside the app. Off Linux, and outside a delegated
    /// service, this only records why there is no root; <c>AppHost</c> reads what it found and says it in the activity log.</para>
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (Core.WindowsCellEgress.Named(args)) return Core.WindowsCellEgress.RunHelper(args);
        Core.AttemptCgroups.ForThisProcess();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TradeAgentApp>()
            .UsePlatformDetect()
            .LogToTrace();
}
