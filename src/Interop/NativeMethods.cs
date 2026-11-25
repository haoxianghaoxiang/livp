using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LiveAlbum.Interop
{
    public static class NativeMethods
    {
        // ---- window chrome ----
        [DllImport("dwmapi.dll", PreserveSig = true)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public const int DwmUseImmersiveDarkMode = 20;
        public const int DwmUseImmersiveDarkModeBefore20H1 = 19;
        public const int DwmWindowCornerPreference = 33;
        public const int DwmSystemBackdropType = 38;

        public const int CornerDefault = 0;
        public const int CornerDoNotRound = 1;
        public const int CornerRound = 2;
        public const int CornerRoundSmall = 3;

        public const int BackdropNone = 1;
        public const int BackdropMica = 2;
        public const int BackdropAcrylic = 3;
        public const int BackdropTabbed = 4;

        /// <summary>Applies Mica on Win11 22H2+; silently does nothing elsewhere.</summary>
        public static bool TryEnableMica(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                int backdrop = BackdropMica;
                int hr = DwmSetWindowAttribute(hwnd, DwmSystemBackdropType, ref backdrop, sizeof(int));
                if (hr != 0) return false;

                int dark = 1;   // callers re-apply the real value afterwards
                DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
                return true;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        public static void TryRoundCorners(IntPtr hwnd)
        {
            try
            {
                int preference = CornerRound;
                DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref preference, sizeof(int));
            }
            catch (Exception)
            {
            }
        }

        // ---- folder picker (IFileOpenDialog with FOS_PICKFOLDERS) ----

        [ComImport]
        [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRCW
        {
        }

        [ComImport]
        [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IntPtr psi);
            void SetFolder(IntPtr psi);
            void GetFolder(out IntPtr ppsi);
            void GetCurrentSelection(out IntPtr ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName(out IntPtr pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IntPtr ppsi);
            void AddPlace(IntPtr psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
            void GetResults(out IntPtr ppenum);
            void GetSelectedItems(out IntPtr ppsai);
        }

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IntPtr ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IntPtr psi, uint hint, out int piOrder);
        }

        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        public static string? PickFolder(IntPtr owner)
        {
            var dialog = new FileOpenDialogRCW();
            try
            {
                IFileOpenDialog open = (IFileOpenDialog)dialog;
                open.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                open.SetTitle("选择照片文件夹");
                open.SetOkButtonLabel("选择此文件夹");

                int hr = open.Show(owner);
                if (hr != 0) return null;   // includes HRESULT_FROM_WIN32(ERROR_CANCELLED)

                open.GetResult(out IntPtr itemPtr);
                if (itemPtr == IntPtr.Zero) return null;

                var item = (IShellItem)Marshal.GetObjectForIUnknown(itemPtr);
                item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr namePtr);
                try
                {
                    return namePtr == IntPtr.Zero ? null : Marshal.PtrToStringUni(namePtr);
                }
                finally
                {
                    if (namePtr != IntPtr.Zero) Marshal.FreeCoTaskMem(namePtr);
                    Marshal.Release(itemPtr);
                }
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (Marshal.IsComObject(dialog)) Marshal.ReleaseComObject(dialog);
            }
        }

        // ---- monitor / DPI ----
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        public const int SwRestore = 9;
    }
}