namespace TouchpadEdgeControl;

internal static class Program
{
    public const string ShowUiEventName = "TouchpadEdgeControl_ShowUi_Event";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(initiallyOwned: true, "TouchpadEdgeControl_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            // Signal the running instance to reveal its tray settings window
            try
            {
                using var evt = EventWaitHandle.OpenExisting(ShowUiEventName);
                evt.Set();
            }
            catch { }
            return;
        }

        bool showOnStart = args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase));
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplicationContext(showOnStart));
    }
}
