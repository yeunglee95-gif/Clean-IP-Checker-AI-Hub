using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace AIHub
{
    // Create, enter and dispose this guard on the application's main STA thread.
    internal sealed class SingleWindow : IDisposable
    {
        EventWaitHandle requested;
        Mutex instance;
        RegisteredWaitHandle listener;
        bool primary;
        volatile bool closed;

        static string Key()
        {
            string directory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
            using (WindowsIdentity user = WindowsIdentity.GetCurrent())
            using (SHA256 hash = SHA256.Create())
            {
                byte[] data = Encoding.UTF8.GetBytes(user.User.Value + "|" + directory);
                return @"Local\AIHub.Native." + BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "");
            }
        }

        internal bool Enter()
        {
            if (closed || instance != null) throw new InvalidOperationException("Already started.");
            string key = Key();
            // Open the event before election so even a request during startup stays pending.
            requested = new EventWaitHandle(false, EventResetMode.AutoReset, key + ".Show");
            instance = new Mutex(false, key + ".Owner");
            try { primary = instance.WaitOne(0); }
            catch (AbandonedMutexException) { primary = true; }
            if (!primary) requested.Set();
            return primary;
        }

        internal void Attach(Window window)
        {
            if (!primary || closed || listener != null || window == null)
                throw new InvalidOperationException("No primary window is available.");
            Dispatcher ui = window.Dispatcher;
            window.Closed += delegate { Dispose(); };
            listener = ThreadPool.RegisterWaitForSingleObject(requested, delegate(object state, bool timeout)
            {
                if (closed || ui.HasShutdownStarted) return;
                ui.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (closed || !window.IsVisible) return;
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                    Window target = window;
                    foreach (Window child in window.OwnedWindows)
                        if (child.IsVisible) { target = child; break; }
                    if (target.WindowState == WindowState.Minimized) target.WindowState = WindowState.Normal;
                    // Respect focus rules and an active modal dialog. A brief topmost
                    // interval makes a second click visible even when Windows only
                    // flashes the taskbar button.
                    if (!target.IsEnabled) return;
                    target.Topmost = true;
                    target.Activate();
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                    timer.Tick += delegate { timer.Stop(); target.Topmost = false; };
                    timer.Start();
                }));
            }, null, Timeout.Infinite, false);
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            if (listener != null) listener.Unregister(null);
            if (primary) instance.ReleaseMutex();
            if (instance != null) instance.Dispose();
            if (requested != null) requested.Dispose();
        }
    }
}
