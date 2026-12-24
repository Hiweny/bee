namespace BeeClient;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); } catch { }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            try { MessageBox.Show("程序出现异常：" + e.Exception.Message, "bee", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) System.Diagnostics.Debug.WriteLine(ex);
        };
        Application.Run(new MainForm());
    }
}
