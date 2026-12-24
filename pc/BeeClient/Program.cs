namespace BeeClient;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 启动最早期先修复历史遗留的失效本地代理，避免带着断网状态进入界面
        try { XrayManager.RestoreSystemProxy(); } catch { }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); } catch { }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { XrayManager.RestoreSystemProxy(); } catch { }
        };
        Application.ApplicationExit += (_, _) =>
        {
            try { XrayManager.RestoreSystemProxy(); } catch { }
        };
        Application.ThreadException += (_, e) =>
        {
            try { MessageBox.Show("程序出现异常：" + e.Exception.Message, "bee", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // 任何未处理异常导致退出前，务必把系统代理还回去
            try { XrayManager.RestoreSystemProxy(); } catch { }
            if (e.ExceptionObject is Exception ex) System.Diagnostics.Debug.WriteLine(ex);
        };
        Application.Run(new MainForm());
    }
}
