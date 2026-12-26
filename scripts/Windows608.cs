using System;
using System.Text;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AbbLab211 {
    // Observe top-level windows of one process. Never activate a window or send it input.
    public static class Windows {
        delegate bool Visitor(IntPtr h, IntPtr unused);
        [DllImport("user32.dll", SetLastError=true)] static extern bool EnumWindows(Visitor visit, IntPtr arg);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint flag);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int size);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder text, int size);
        public sealed class Window {
            public long Id;
            public string Title, ClassName;
            public bool Blocking;
        }
        static bool OwnedBy(IntPtr h, uint process) {
            uint id;
            return h != IntPtr.Zero && GetWindowThreadProcessId(h,out id)!=0 && id==process;
        }
        public static Window[] Read(uint process) {
            var results=new List<Window>();
            if(!EnumWindows(delegate(IntPtr h,IntPtr unused) {
                if(!OwnedBy(h,process) || !IsWindowVisible(h) || !IsWindowEnabled(h)) return true;
                IntPtr owner=GetWindow(h,4); // GW_OWNER
                bool modal=OwnedBy(owner,process) && !IsWindowEnabled(owner);
                var cls=new StringBuilder(128);
                GetClassName(h,cls,cls.Capacity);
                if(!modal && cls.ToString()!="#32770") return true;
                var text=new StringBuilder(161);
                GetWindowText(h,text,text.Capacity);
                if(OwnedBy(h,process) && IsWindowVisible(h) && IsWindowEnabled(h))
                    results.Add(new Window{Id=h.ToInt64(),Title=text.ToString(),ClassName=cls.ToString(),Blocking=modal});
                return true;
            },IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            results.Sort((a,b)=>a.Id.CompareTo(b.Id));
            return results.ToArray();
        }
    }
}
