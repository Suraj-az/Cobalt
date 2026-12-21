using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class DesktopTest
{
    // Only desktop creation, enumeration and inspection. No switching or input APIs.
    const string User = "user32.dll", Kernel = "kernel32.dll";
    [DllImport(User, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr sa);
    [DllImport(User)] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport(User)] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport(Kernel)] static extern uint GetCurrentThreadId();
    [DllImport(User, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder value, int bytes, out int needed);
    [DllImport(User, SetLastError=true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    delegate bool Visit(IntPtr window, IntPtr context);
    [DllImport(User, SetLastError=true)] static extern bool EnumDesktopWindows(IntPtr desk, Visit visit, IntPtr data);
    [DllImport(User)] static extern bool IsWindowVisible(IntPtr window);
    [DllImport(User)] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        public int size;
        public string reserved, desktop, title;
        public uint x,y,width,height,cols,rows,fill,flags;
        public ushort show, reservedSize;
        public IntPtr reservedData, input, output, error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { public IntPtr process, thread; public uint pid, tid; }
    [StructLayout(LayoutKind.Sequential)]
    struct Limits {
        public long processTime, jobTime;
        public uint flags;
        public UIntPtr minMemory, maxMemory;
        public uint processCount;
        public UIntPtr affinity;
        public uint priority, scheduling;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits {
        public Limits basic;
        public ulong reads, writes, other, bytesRead, bytesWritten, bytesOther;
        public UIntPtr processMemory, jobMemory, peakProcess, peakJob;
    }
    [DllImport(Kernel, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateProcess(string exe, StringBuilder command, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string cwd, ref Startup startup, out ProcessInfo child);
    [DllImport(Kernel, SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr sa, string name);
    [DllImport(Kernel, SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedLimits data, int size);
    [DllImport(Kernel, SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport(Kernel, SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
    [DllImport(Kernel, SetLastError=true)] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport(Kernel, SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport(Kernel)] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport(Kernel)] static extern bool CloseHandle(IntPtr handle);

    static void Check(bool ok, string action) {
        if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), action + " failed (" + Marshal.GetLastWin32Error() + ")");
    }
    static string Name(IntPtr desktop) {
        var buffer = new StringBuilder(256);
        int needed;
        Check(GetUserObjectInformation(desktop, 2, buffer, buffer.Capacity*2, out needed), "Read desktop name");
        return buffer.ToString();
    }
    public static void Verify(string expected) {
        if (Name(GetThreadDesktop(GetCurrentThreadId())) != expected)
            throw new InvalidOperationException("Worker desktop mismatch");
    }
    // Called inside the worker to confirm a particular child displayed its window here.
    public static bool ObserveWindow(Process process, int milliseconds) {
        IntPtr desktop = GetThreadDesktop(GetCurrentThreadId());
        var watch = Stopwatch.StartNew();
        bool found = false;
        int id = process.Id;
        Visit match = delegate(IntPtr window, IntPtr unused) {
            uint pid;
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out pid) != 0 && pid == id) found = true;
            return !found;
        };
        while (!process.HasExited && watch.ElapsedMilliseconds < milliseconds) {
            EnumDesktopWindows(desktop, match, IntPtr.Zero);
            if (found) return true;
            process.WaitForExit(100);
        }
        return false;
    }
    static void CheckInput(string name) {
        IntPtr input = OpenInputDesktop(0, false, 1);
        Check(input != IntPtr.Zero, "Inspect input desktop");
        try {
            if (Name(input) == name) throw new InvalidOperationException("Test desktop became active");
        } finally { CloseDesktop(input); }
    }
    public static int Run(string exe, string args, string cwd, string name, int seconds, bool requireWindow, bool quiet) {
        IntPtr desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x43, IntPtr.Zero);
        Check(desktop != IntPtr.Zero, "Create test desktop");
        IntPtr job = IntPtr.Zero;
        ProcessInfo child = new ProcessInfo();
        bool assigned = false;
        try {
            CheckInput(name);
            job = CreateJobObject(IntPtr.Zero, null);
            Check(job != IntPtr.Zero, "Create job");
            var limits = new ExtendedLimits();
            limits.basic.flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (quiet) {
                // Limit every descendant to the first two available logical processors.
                long available = Process.GetCurrentProcess().ProcessorAffinity.ToInt64();
                long first = available & -available;
                long rest = available ^ first;
                limits.basic.affinity = new UIntPtr(unchecked((ulong)(first | (rest & -rest))));
                limits.basic.priority = 0x4000; // BELOW_NORMAL_PRIORITY_CLASS
                limits.basic.flags |= 0x10 | 0x20; // AFFINITY | PRIORITY_CLASS
            }
            Check(SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits)), "Set job cleanup");
            var start = new Startup { size = Marshal.SizeOf(typeof(Startup)), desktop = name };
            // Suspended until contained in the job, no console, quiet by default.
            Check(CreateProcess(exe, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero,
                false, quiet ? 0x08004004u : 0x08000004u, IntPtr.Zero, cwd, ref start, out child), "Launch worker");
            assigned = AssignProcessToJobObject(job, child.process);
            Check(assigned, "Assign worker to job");
            Check(ResumeThread(child.thread) != uint.MaxValue, "Resume worker");
            var watch = Stopwatch.StartNew();
            var seen = new HashSet<uint>();
            int samples = 0;
            Visit count = delegate(IntPtr hwnd, IntPtr unused) {
                uint pid;
                if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out pid) != 0) seen.Add(pid);
                return true;
            };
            while (true) {
                uint result = WaitForSingleObject(child.process, 100);
                CheckInput(name);
                samples++;
                if (result == 0) break;
                Check(result == 258, "Wait for worker");
                EnumDesktopWindows(desktop, count, IntPtr.Zero);
                if (watch.Elapsed.TotalSeconds >= seconds) throw new TimeoutException("Test deadline exceeded");
            }
            Console.WriteLine("Inactive desktop checks: {0}. Processes with visible windows on test desktop: {1}.", samples, seen.Count);
            int exit;
            Check(GetExitCodeProcess(child.process, out exit), "Read worker exit");
            if (exit == 0 && requireWindow && seen.Count == 0) throw new InvalidOperationException("No test window observed");
            return exit;
        } finally {
            if (!assigned && child.process != IntPtr.Zero) TerminateProcess(child.process, 1);
            if (job != IntPtr.Zero) CloseHandle(job);
            if (child.thread != IntPtr.Zero) CloseHandle(child.thread);
            if (child.process != IntPtr.Zero) CloseHandle(child.process);
            CloseDesktop(desktop);
        }
    }
}
