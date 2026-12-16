using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Runtime.InteropServices;
using System.Collections.Generic;

interface IWindow {
    string Identity {get;}
    string Title {get;}
    bool Minimized {get;}
    Bitmap Grab();
    void Input(Size expected,int x,int y,int wheel);
}

sealed class Mini : IWindow {
    public string Title { get; private set; }
    public string Identity { get; private set; }
    public bool Minimized { get { return IsIconic(root); } }
    const string app = "WeChatAppEx";
    readonly IntPtr root;
    readonly uint pid;
    readonly uint tid;
    readonly long born;
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int l,t,r,b; }
    [StructLayout(LayoutKind.Sequential)] struct XY { public int x,y; public XY(int a, int b) { x=a;y=b; } }
    delegate bool EnumCb(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumCb cb, IntPtr data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder t,int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder t,int length);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint which);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc,uint flags);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref XY xy);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll", SetLastError=true)] static extern bool PostMessage(IntPtr h,uint msg,IntPtr wparam,IntPtr lparam);
    static string Name(IntPtr h) { var buf=new StringBuilder(240);GetWindowText(h,buf,buf.Capacity);return buf.ToString(); }
    static long CheckProcess(uint p,bool verifyPath) {
        try { using(var proc=Process.GetProcessById((int)p)) {
            if (!proc.ProcessName.Equals(app,StringComparison.OrdinalIgnoreCase))return 0;
            if (verifyPath) {
                var path=proc.MainModule.FileName;
                if(path.IndexOf(@"\Tencent\",StringComparison.OrdinalIgnoreCase)<0 ||
                  !path.EndsWith(@"\WeChatAppEx.exe",StringComparison.OrdinalIgnoreCase))return 0;
            }
            return proc.StartTime.ToFileTimeUtc();
        } } catch {} return 0;
    }
    Mini(IntPtr h,uint p,uint t,long birth,string name) {
        root=h;pid=p;tid=t;born=birth;Title=name;
        Identity=pid+"."+born+"."+tid+"."+root.ToInt64()+"."+Title;
    }
    // Only inspect visible standalone windows owned by the mini-program runtime.
    public static List<IWindow> Find() {
        var result=new List<IWindow>();
        var procs=new Dictionary<uint,long>();
        foreach(var pr in Process.GetProcessesByName(app)) {
            using(pr) {
                uint id=(uint)pr.Id;long birth=CheckProcess(id,true);
                if(birth!=0) procs[id]=birth;
            }
        }
        if(procs.Count==0)return result;
        EnumWindows(delegate(IntPtr h,IntPtr d) {
            uint p;uint t=GetWindowThreadProcessId(h,out p);long birth;
            if(t==0 || !procs.TryGetValue(p,out birth) || !IsWindowVisible(h) || GetWindow(h,4)!=IntPtr.Zero)return true;
            var kind=new StringBuilder(96);GetClassName(h,kind,kind.Capacity);
            if(!kind.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal))return true;
            string name=Name(h);
            if(string.IsNullOrWhiteSpace(name)||name=="微信"||name=="WeChat"||name=="微信小程序"||name=="小程序")return true;
            Rect r;if(!IsIconic(h)&&(!GetClientRect(h,out r)||r.r<160||r.b<180))return true;
            result.Add(new Mini(h,p,t,birth,name));
            return true;
        },IntPtr.Zero);
        return result;
    }
    public static void Start(){ SetProcessDpiAwarenessContext(new IntPtr(-4)); }
    bool OwnerMatches() { uint actual;return GetWindowThreadProcessId(root,out actual)==tid && actual==pid; }
    bool Same { get { return OwnerMatches() && Name(root)==Title && CheckProcess(pid,false)==born; } }
    Size Dimensions() {
        if(!Same||!IsWindowVisible(root)) throw new InvalidOperationException("原窗口已关闭或变化，请重新选择小程序。");
        if(IsIconic(root)) throw new InvalidOperationException("请从任务栏还原小程序，可让其他窗口遮住它。");
        if(IsHungAppWindow(root)) throw new InvalidOperationException("微信暂时没有响应，正在等待恢复。");
        Rect r;if(!GetClientRect(root,out r)||r.r<160||r.b<180||r.r>4096||r.b>4096||r.r*r.b>9000000) throw new InvalidOperationException("请调整小程序窗口大小。");
        return new Size(r.r,r.b);
    }
    public Bitmap Grab() {
        var size=Dimensions();
        var bmp=new Bitmap(size.Width,size.Height,PixelFormat.Format24bppRgb);
        try {
            using(var g=Graphics.FromImage(bmp)) {
                IntPtr dc=g.GetHdc();bool ok;
                try {ok=PrintWindow(root,dc,3);} finally { g.ReleaseHdc(dc); }
                if(!ok)throw new InvalidOperationException("微信暂时未返回画面。");
            }
            if(size!=Dimensions())throw new InvalidOperationException("窗口尺寸正在调整。");
            return bmp;
        } catch {bmp.Dispose();throw;}
    }
    static IntPtr Pack(XY pt) { return new IntPtr(unchecked((pt.y<<16)|(pt.x&65535))); }
    void Send(uint msg,int w, XY pt) {
        if(!OwnerMatches()||!PostMessage(root,msg,new IntPtr(w),Pack(pt)))throw new InvalidOperationException("窗口没有接收操作，请检查微信。");
    }
    public void Input(Size expected,int x,int y,int wheel) {
        if(expected!=Dimensions() || !IsWindowEnabled(root))throw new InvalidOperationException("窗口已变化，请等画面刷新后再操作。");
        if(x<0 || y<0 || x>=expected.Width || y>=expected.Height || Math.Abs((long)wheel)>3)
            throw new InvalidOperationException("操作超出画面边界。");
        int dpi=(int)GetDpiForWindow(root);
        if(y<66*dpi/96 && (x>expected.Width-135*dpi/96 || y<17*dpi/96))
            throw new InvalidOperationException("微信窗口菜单请在原窗口操作。");
        var pt=new XY(x,y);
        Send(0x0200,0,pt);
        if(wheel==0) {
            Send(0x0201,1,pt);
            Send(0x0202,0,pt);
        } else {
            var abs=pt;if(!ClientToScreen(root,ref abs))throw new InvalidOperationException("无法定位小程序。");
            Send(0x020A,(-wheel*120)<<16,abs);
        }
    }
}
