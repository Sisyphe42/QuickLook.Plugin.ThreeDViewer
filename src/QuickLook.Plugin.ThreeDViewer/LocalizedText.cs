using System.Globalization;
using System.Resources;

namespace QuickLook.Plugin.ThreeDViewer
{
    internal static class LocalizedText
    {
        private static readonly ResourceManager Resources = new ResourceManager(
            "QuickLook.Plugin.ThreeDViewer.Strings", typeof(LocalizedText).Assembly);

        internal static string Get(string key)
        {
            return Resources.GetString(key, CultureInfo.CurrentUICulture);
        }

        internal static string Format(string key, params object[] values)
        {
            return string.Format(CultureInfo.CurrentCulture, Get(key), values);
        }
    }
}
