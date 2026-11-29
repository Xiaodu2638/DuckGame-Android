using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Util;

namespace DuckGame.Android
{
    internal static class UpdateConfig
    {
        /// <summary>
        /// Set this to your own release repository, e.g. "yourname/DuckGameRebuilt-Android".
        /// Leave empty to disable update checks until the fork/release page exists.
        /// Release tags must look like "android-v7" (7 = Android versionCode).
        /// </summary>
        public const string Repository = "Xiaodu2638/DuckGame-Android";

        public const string TagPrefix = "android-v";
    }

    internal static class UpdateChecker
    {
        private const string Tag = "DuckGameAndroid";
        private const string Prefs = "duckgame_update";
        private const long CheckIntervalSeconds = 6 * 60 * 60;

        public static async void Check(Activity activity, bool force = false)
        {
            if (string.IsNullOrEmpty(UpdateConfig.Repository))
            {
                Log.Info(Tag, "Update check disabled (UpdateConfig.Repository is empty)");
                return;
            }

            try
            {
                var prefs = activity.GetSharedPreferences(Prefs, FileCreationMode.Private);
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                long last = prefs.GetLong("last_check", 0);
                if (!force && now - last < CheckIntervalSeconds)
                {
                    return;
                }
                prefs.Edit().PutLong("last_check", now).Apply();

                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(7) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("DuckGameRebuilt-Android");
                string json = await http.GetStringAsync(
                    "https://api.github.com/repos/" + UpdateConfig.Repository + "/releases/latest");
                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement root = document.RootElement;

                string tag = root.TryGetProperty("tag_name", out JsonElement tagElement)
                    ? (tagElement.GetString() ?? string.Empty)
                    : string.Empty;
                int remoteCode = ParseVersionCode(tag);
                if (remoteCode <= 0)
                {
                    Log.Warn(Tag, "Update tag is not android-v<code>: " + tag);
                    return;
                }

                int localCode = LocalVersionCode(activity);
                if (remoteCode <= localCode)
                {
                    return;
                }

                int ignored = prefs.GetInt("ignored_code", 0);
                if (!force && ignored == remoteCode)
                {
                    return;
                }

                string name = root.TryGetProperty("name", out JsonElement nameElement)
                    ? (nameElement.GetString() ?? tag)
                    : tag;
                string body = root.TryGetProperty("body", out JsonElement bodyElement)
                    ? (bodyElement.GetString() ?? string.Empty)
                    : string.Empty;
                string htmlUrl = root.TryGetProperty("html_url", out JsonElement htmlElement)
                    ? (htmlElement.GetString() ?? string.Empty)
                    : "https://github.com/" + UpdateConfig.Repository + "/releases";
                string apkUrl = FindApk(root);

                if (activity.IsFinishing || activity.IsDestroyed)
                {
                    return;
                }

                activity.RunOnUiThread(() => ShowDialog(
                    activity, prefs, remoteCode, localCode, name, body, htmlUrl, apkUrl));
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "Update check failed: " + e.Message);
            }
        }

        private static void ShowDialog(
            Activity activity,
            ISharedPreferences prefs,
            int remoteCode,
            int localCode,
            string name,
            string notes,
            string htmlUrl,
            string apkUrl)
        {
            if (string.IsNullOrEmpty(notes))
            {
                notes = "有新版本可以更新。";
            }
            if (notes.Length > 900)
            {
                notes = notes.Substring(0, 900) + "...";
            }

            string target = string.IsNullOrEmpty(apkUrl) ? htmlUrl : apkUrl;
            var dialog = new AlertDialog.Builder(activity)
                .SetTitle("发现新版本  v" + remoteCode)
                .SetMessage(name + "\n\n当前版本 code: " + localCode +
                            "\n\n" + notes)
                .SetPositiveButton("下载", (sender, args) => OpenUrl(activity, target))
                .SetNeutralButton("跳过此版本", (sender, args) =>
                {
                    prefs.Edit().PutInt("ignored_code", remoteCode).Apply();
                })
                .SetNegativeButton("以后", (sender, args) => { })
                .Create();
            dialog.Show();
        }

        private static void OpenUrl(Activity activity, string url)
        {
            try
            {
                var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url));
                intent.AddFlags(ActivityFlags.NewTask);
                activity.StartActivity(intent);
            }
            catch (Exception e)
            {
                Log.Warn(Tag, "Could not open update URL: " + e.Message);
            }
        }

        private static int LocalVersionCode(Activity activity)
        {
            PackageInfo info = activity.PackageManager.GetPackageInfo(
                activity.PackageName, 0);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            {
                return (int)info.LongVersionCode;
            }
            return info.VersionCode;
        }

        private static int ParseVersionCode(string tag)
        {
            if (string.IsNullOrEmpty(tag) ||
                !tag.StartsWith(UpdateConfig.TagPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            string number = tag.Substring(UpdateConfig.TagPrefix.Length);
            return int.TryParse(number, out int code) && code > 0 ? code : 0;
        }

        private static string FindApk(JsonElement root)
        {
            if (!root.TryGetProperty("assets", out JsonElement assets) ||
                assets.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }

            string fallback = string.Empty;
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out JsonElement nameElement)
                    ? (nameElement.GetString() ?? string.Empty)
                    : string.Empty;
                string url = asset.TryGetProperty("browser_download_url", out JsonElement urlElement)
                    ? (urlElement.GetString() ?? string.Empty)
                    : string.Empty;
                if (string.IsNullOrEmpty(url) || !url.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (name.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return url;
                }
                if (string.IsNullOrEmpty(fallback))
                {
                    fallback = url;
                }
            }
            return fallback;
        }
    }
}
