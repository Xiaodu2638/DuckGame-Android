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

        /// <summary>True when running under the Android host.</summary>
        public static bool IsAndroid =>
            !string.IsNullOrEmpty(StorageRoot) && !string.IsNullOrEmpty(GameRoot);

        public static string StoragePath(string relative) =>
            string.IsNullOrEmpty(StorageRoot) ? relative : System.IO.Path.Combine(StorageRoot, relative);

        public static string GamePath(string relative) =>
            string.IsNullOrEmpty(GameRoot) ? relative : System.IO.Path.Combine(GameRoot, relative);

        private static readonly object TraceLock = new object();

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
