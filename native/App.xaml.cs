using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace ZhimoMath;

public partial class App : Application
{
    // 启动/运行崩溃不能再静默退出：写 crash.log 并弹窗，方便实机定位。
    // 处理器在构造函数里就装好（早于 StartupUri 创建主窗口），
    // 窗口 XAML/构造阶段崩溃也能被抓住；同时落一条 startup.log，
    // 用来区分「进程根本没起来（拦截/架构）」和「起来后崩了」。
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Report(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Report(args.Exception);
            args.SetObserved();
        };
        Log("startup.log", "process started");
    }

    private static string LogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ZhimoMath");

    private static void Log(string file, string message)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            File.AppendAllText(Path.Combine(LogDir, file),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
        }
        catch { /* 日志写不了也不能掩盖原始错误 */ }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Report(e.Exception);
        e.Handled = true;
        Shutdown(1);
    }

    private static void Report(Exception? ex)
    {
        if (ex == null) return;
        string detail = ex.ToString();
        Log("crash.log", detail + "\n");
        try
        {
            MessageBox.Show(
                "知墨数学启动时出错了，把下面这段截图发给开发者就能定位：\n\n" + detail,
                "知墨数学", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { /* 弹窗失败时至少日志已留 */ }
    }
}
