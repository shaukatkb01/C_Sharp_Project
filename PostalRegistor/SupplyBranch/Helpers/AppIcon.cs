using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Provides the single application icon (embedded multi-size .ico) so every
    /// window, the taskbar and the desktop shortcut show the same branding.
    /// </summary>
    public static class AppIcon
    {
        private static Icon instance;
        private static bool attempted;

        public static Icon Value
        {
            get
            {
                if (!attempted)
                {
                    attempted = true;
                    instance = Load();
                }

                return instance;
            }
        }

        private static Icon Load()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream("SupplyBranch.AppIcon.ico"))
                {
                    if (stream != null)
                        return new Icon(stream);
                }
            }
            catch
            {
                // Fall back to the icon compiled into the executable.
            }

            try
            {
                return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
                return null;
            }
        }

        public static void Apply(Form form)
        {
            if (form == null)
                return;

            Icon icon = Value;

            if (icon != null)
                form.Icon = icon;
        }
    }
}
