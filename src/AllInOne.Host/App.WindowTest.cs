#if DEBUG && AIO_TEST
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using AllInOne.Core;
using AllInOne.Core.Modules;

namespace AllInOne.Host;

public partial class App
{
    // Изолированный тест без трея, сигналов, проверки обновлений и запуска модулей.
    private void RunWindowTest()
    {
        var root = System.IO.Directory.CreateTempSubdirectory("aio-window-");
        try
        {
            AppPaths.UseRoot(root.FullName);
            AppPaths.EnsureCreated();
            Manager = new ModuleManager(this, ReadBuiltinCatalog(), ModuleFactories.All());
            Manager.Load();
            var thread = GetCurrentThreadId();
            var nested = false;
            Exception? error = null;
            // WH_CBT на своём потоке позволяет повторить запрос прямо в CreateWindow.
            HookProc callback = (code, w, l) =>
            {
                if (code == 3 /* HCBT_CREATEWND */ && !nested && _window != null)
                {
                    nested = true;
                    try { ShowMainWindow(); }
                    catch (Exception ex) { error = ex; }
                }
                return CallNextHookEx(0, code, w, l);
            };
            var hook = SetWindowsHookEx(5, callback, 0, thread);
            if (hook == 0) throw new InvalidOperationException("WH_CBT");
            try { ShowMainWindow(); }
            finally
            {
                UnhookWindowsHookEx(hook);
                GC.KeepAlive(callback);
            }
            if (!nested || error != null) throw new InvalidOperationException("Nested Show", error);

            for (var i = 0; i < 20; i++)
            {
                var tray = Manager.Settings.CloseToTray = i % 2 == 0;
                ShowMainWindow();
                var window = _window!;
                window.WindowState = WindowState.Minimized;
                ShowMainWindow();
                if (window.WindowState != WindowState.Normal || VisibleWindows(thread) != 1)
                    throw new InvalidOperationException($"Restore #{i}");
                window.Closing += Reopen;
                SendMessage(new WindowInteropHelper(window).Handle, 0x0010 /* WM_CLOSE */, 0, 0);
                window.Closing -= Reopen;
                if (VisibleWindows(thread) != 0 || (tray ? _window != window : _window != null))
                    throw new InvalidOperationException($"Close #{i}");
            }
            Console.WriteLine("Window test passed (nested Show, minimize, WM_CLOSE, tray on/off).");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Shutdown(1);
        }
        finally { root.Delete(true); }

        void Reopen(object? sender, System.ComponentModel.CancelEventArgs e) => ShowMainWindow();
    }

    private static int VisibleWindows(uint thread)
    {
        var count = 0;
        EnumThreadWindows(thread, (w, _) =>
        {
            var title = new StringBuilder(128);
            GetWindowText(w, title, title.Capacity);
            if (IsWindowVisible(w) && title.ToString() == WindowTitle) count++;
            return true;
        }, 0);
        return count;
    }

    private delegate nint HookProc(int code, nint w, nint l);
    private delegate bool EnumProc(nint w, nint l);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32")] private static extern nint SetWindowsHookEx(int type, HookProc callback, nint module, uint thread);
    [DllImport("user32")] private static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("user32")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] private static extern bool EnumThreadWindows(uint thread, EnumProc callback, nint l);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder title, int size);
    [DllImport("user32")] private static extern nint SendMessage(nint window, int message, nint w, nint l);
}
#endif
