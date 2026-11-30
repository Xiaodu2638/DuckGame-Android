using System;

namespace DuckGame
{
    /// <summary>
    /// Paths supplied by the Android host before the game starts.
    /// On desktop these stay null and the original path discovery is used.
    /// </summary>
    public static class AndroidRuntime
    {
        /// <summary>Writable root for saves/options/mods (Context.FilesDir).</summary>
        public static string StorageRoot;

        /// <summary>Read-only-at-install, writable-at-runtime game root containing Content/.</summary>
        public static string GameRoot;

        /// <summary>
        /// Optional user-visible save root (for example
        /// /storage/emulated/0/DuckGameRebuilt). Null keeps saves private.
        /// </summary>
        public static string ExternalSaveRoot;

        /// <summary>Set when the Android activity was launched in join mode.</summary>
        public static string JoinAddress;

        /// <summary>
        /// True when world layers render into the full screen surface instead of
        /// a centered 16:9 letterbox. Read by the renderer (Graphics/Layer), so
        /// the host must set it before Graphics.Initialize runs.
        /// </summary>
        public static bool WidescreenWorld;

        /// <summary>
        /// The real drawable size of the window, in pixels, published by the host
        /// before the game starts.
        ///
        /// MonoMain otherwise takes its adapter size from
        /// GraphicsAdapter.CurrentDisplayMode, and on Android that is a virtual
        /// desktop mode (commonly 800x450) rather than the panel. Sizing the game
        /// from that value is what made the resolution list offer 800x450, left
        /// bars around the picture and put the touch overlay's safe area in the
        /// wrong place.
        /// </summary>
        public static int SurfaceWidth;

        public static int SurfaceHeight;

        private static volatile bool _paused;

        /// <summary>
        /// True while the Activity is not in the foreground, set by the host in
        /// OnPause and cleared in OnResume.
        ///
        /// The game loop reads this and parks instead of updating or drawing.
        /// Without it the loop kept running at full speed in the background
        /// against a GL context Android had already frozen or destroyed, and
        /// coming back presented a stale surface: the "picture is frozen after
        /// switching away" report. It is separate from Graphics.inFocus on
        /// purpose, because that flag also gates every input path and a false
        /// negative there would make the game uncontrollable.
        ///
        /// volatile: written on the UI thread, polled on the game thread.
        /// </summary>
        public static bool Paused
        {
            get => _paused;
            set => _paused = value;
        }

        /// <summary>True when running under the Android host.</summary>
        public static bool IsAndroid =>
            !string.IsNullOrEmpty(StorageRoot) && !string.IsNullOrEmpty(GameRoot);

        public static string StoragePath(string relative) =>
            string.IsNullOrEmpty(StorageRoot) ? relative : System.IO.Path.Combine(StorageRoot, relative);

        public static string GamePath(string relative) =>
            string.IsNullOrEmpty(GameRoot) ? relative : System.IO.Path.Combine(GameRoot, relative);

        /// <summary>
        /// Optional sink for host-side logging, set by the Android activity so
        /// diagnostics land in logcat next to the rest of the port's messages.
        /// Null on desktop, where Trace() only writes the trace file.
        /// </summary>
        public static Action<string> LogSink;

        private static readonly object TraceLock = new object();

        /// <summary>
        /// Logs to logcat when a sink is installed, always to trace.txt.
        /// Called by renderer diagnostics that must be readable without a
        /// debugger attached, so it never throws.
        /// </summary>
        public static void Log(string message)
        {
            try
            {
                Action<string> sink = LogSink;
                if (sink != null)
                {
                    sink(message);
                    return;
                }
            }
            catch
            {
            }
            Trace(message);
        }

        public static void Trace(string message)
        {
            try
            {
                lock (TraceLock)
                {
                    System.IO.File.AppendAllText(
                        StoragePath("trace.txt"),
                        DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\n");
                }
            }
            catch
            {
            }
        }
    }
}
