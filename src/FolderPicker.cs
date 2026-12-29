using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Linguist
{
    internal static class FolderPicker
    {
        // IFileDialog on the system FileOpenDialog. Keep the unused COM slots in vtable order.
        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes();
            void SetFileTypeIndex();
            void GetFileTypeIndex();
            void Advise();
            void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder();
            void SetFolder();
            void GetFolder();
            void GetCurrentSelection();
            void SetFileName();
            void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel();
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler();
            void GetParent();
            void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        public static string Choose(Window owner)
        {
            const uint pickFolders = 0x20, forceFileSystem = 0x40, pathMustExist = 0x800;
            const uint fileSystemPath = 0x80058000;
            const int cancelled = unchecked((int)0x800704C7);
            var clsid = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
            var dialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
            IShellItem item = null;
            try
            {
                dialog.GetOptions(out var options);
                dialog.SetOptions(options | pickFolders | forceFileSystem | pathMustExist);
                dialog.SetTitle("Выберите папку проекта");
                dialog.SetOkButtonLabel("Выбрать папку");
                int status = dialog.Show(new WindowInteropHelper(owner).Handle);
                if (status == cancelled) return null;
                Marshal.ThrowExceptionForHR(status);
                dialog.GetResult(out item);
                item.GetDisplayName(fileSystemPath, out var path);
                return path;
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
                Marshal.ReleaseComObject(dialog);
            }
        }
    }
}
