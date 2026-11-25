using System;
using Microsoft.Win32;
using LiveAlbum.Core;

namespace LiveAlbum.Interop
{
    /// <summary>
    /// .livp open-with registration. Only writes HKCU and only the
    /// OpenWithProgids list — Windows 11 protects UserChoice, so the user still
    /// confirms once under Settings > Default apps.
    /// </summary>
    public static class FileAssociation
    {
        private const string ProgId = "LiveAlbum.Livp";
        private const string Extension = ".livp";

        public static bool IsRegistered()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\.livp\OpenWithProgids");
                return key?.GetValue(ProgId) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool Register(string exePath)
        {
            try
            {
                using (RegistryKey progIdKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
                {
                    progIdKey.SetValue(null, "LIVP 实况照片");
                    progIdKey.SetValue("FriendlyTypeName", "LIVP 实况照片");

                    using RegistryKey command = progIdKey.CreateSubKey(@"shell\open\command");
                    command.SetValue(null, "\"" + exePath + "\" \"%1\"");
                }

                using (RegistryKey defaultIcon = Registry.CurrentUser.CreateSubKey(
                    @"Software\Classes\" + ProgId + @"\DefaultIcon"))
                {
                    defaultIcon.SetValue(null, "\"" + exePath + "\",0");
                }

                using (RegistryKey ext = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + Extension))
                {
                    ext.SetValue("PerceivedType", "image");
                }

                using (RegistryKey openWith = Registry.CurrentUser.CreateSubKey(
                    @"Software\Classes\" + Extension + @"\OpenWithProgids"))
                {
                    openWith.SetValue(ProgId, new byte[0], RegistryValueKind.Binary);
                }

                Logger.Current.Info("已注册 .livp 打开方式（HKCU）");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("注册文件关联失败: " + ex.Message);
                return false;
            }
        }

        public static bool Unregister()
        {
            try
            {
                using (RegistryKey? openWith = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\.livp\OpenWithProgids", writable: true))
                {
                    openWith?.DeleteValue(ProgId, throwOnMissingValue: false);
                }

                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + ProgId, throwOnMissingSubKey: false);
                Logger.Current.Info("已取消 .livp 打开方式");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("取消文件关联失败: " + ex.Message);
                return false;
            }
        }
    }
}