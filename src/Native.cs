using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CobaltNative
{
    public class Job : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void N(string p) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(p)); }

        private bool _enabled = true;
        public bool Enabled { get { return _enabled; } set { if (_enabled != value) { _enabled = value; N("Enabled"); } } }
        private string _name = "";
        public string Name { get { return _name; } set { _name = value; N("Name"); } }
        private string _summary = "";
        public string Summary { get { return _summary; } set { _summary = value; N("Summary"); } }
        private string _note = "";
        public string Note { get { return _note; } set { _note = value; N("Note"); } }
        private string _status = "Queued";
        public string Status { get { return _status; } set { _status = value; N("Status"); } }
        private string _kind = "queued";
        public string StatusKind { get { return _kind; } set { _kind = value; N("StatusKind"); } }
        private double _progress;
        public double Progress { get { return _progress; } set { _progress = value; N("Progress"); } }
        private string _ptext = "";
        public string ProgressText { get { return _ptext; } set { _ptext = value; N("ProgressText"); } }
        private string _info = "";
        public string Info { get { return _info; } set { _info = value; N("Info"); } }
        private string _output = "";
        public string Output { get { return _output; } set { _output = value; N("Output"); } }
        public object Data { get; set; }
        private object _thumb;
        public object Thumb { get { return _thumb; } set { _thumb = value; N("Thumb"); } }
    }

    public static class Win
    {
        [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList(uint[] list, uint count);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);

        public static int ConsoleProcessCount() { try { var a = new uint[16]; return (int)GetConsoleProcessList(a, 16); } catch { return 0; } }
        public static void Suspend(IntPtr h) { NtSuspendProcess(h); }
        public static void Resume(IntPtr h) { NtResumeProcess(h); }
        public static void KeepAwake(bool on) { SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); }
        public static void StyleTitleBar(IntPtr h, int caption, int text, bool dark)
        {
            try
            {
                int one = dark ? 1 : 0;
                DwmSetWindowAttribute(h, 20, ref one, 4);
                if (caption >= 0) DwmSetWindowAttribute(h, 35, ref caption, 4);
                if (text >= 0) DwmSetWindowAttribute(h, 36, ref text, 4);
            }
            catch { }
        }
    }

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
        void GetResults(out IShellItemArray ppenum);
        void GetSelectedItems(out IShellItemArray ppsai);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
        void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
        void GetAttributes(int dwAttribFlags, uint sfgaoMask, out uint psfgaoAttribs);
        void GetCount(out uint pdwNumItems);
        void GetItemAt(uint dwIndex, out IShellItem ppsi);
        void EnumItems(out IntPtr ppenumShellItems);
    }

    public static class Dialogs
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem ppv);

        public static string[] PickFolders(IntPtr owner, string title, string initial, bool multi)
        {
            var result = new List<string>();
            IFileOpenDialog dlg = (IFileOpenDialog)new FileOpenDialogRCW();
            try
            {
                uint opts; dlg.GetOptions(out opts);
                opts |= 0x20u | 0x40u | 0x800u;          // PICKFOLDERS | FORCEFILESYSTEM | PATHMUSTEXIST
                if (multi) opts |= 0x200u;               // ALLOWMULTISELECT
                dlg.SetOptions(opts);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(initial) && System.IO.Directory.Exists(initial))
                {
                    try { IShellItem f; SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out f); if (f != null) dlg.SetFolder(f); } catch { }
                }
                if (dlg.Show(owner) != 0) return result.ToArray();
                IShellItemArray arr = null;
                try { dlg.GetResults(out arr); } catch { arr = null; }
                if (arr != null)
                {
                    uint n = 0;
                    try { arr.GetCount(out n); } catch { n = 0; }
                    for (uint i = 0; i < n; i++)
                    {
                        try
                        {
                            IShellItem it; arr.GetItemAt(i, out it);
                            if (it == null) continue;
                            string p; it.GetDisplayName(0x80058000u, out p);
                            if (!string.IsNullOrEmpty(p)) result.Add(p);
                        }
                        catch { }
                    }
                }
                if (result.Count == 0)
                {
                    try
                    {
                        IShellItem one; dlg.GetResult(out one);
                        if (one != null) { string p; one.GetDisplayName(0x80058000u, out p); if (!string.IsNullOrEmpty(p)) result.Add(p); }
                    }
                    catch { }
                }
            }
            finally { Marshal.ReleaseComObject(dlg); }
            return result.ToArray();
        }
    }
}
