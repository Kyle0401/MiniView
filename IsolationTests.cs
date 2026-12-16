using System;
using System.Collections.Generic;
using System.Drawing;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;

sealed class FakeWindow : IWindow {
    public string Identity {get;set;}
    public string Title {get{return "同名小程序";}}
    public bool Minimized {get;set;}
    public int Clicks, Scroll;
    public ManualResetEventSlim Entered, Resume;
    public Bitmap Grab(){
        if(Entered!=null){Entered.Set();Resume.Wait(3000);}
        return new Bitmap(240,360);
    }
    public void Input(Size size,int x,int y,int wheel){
        if(size.Width!=240||size.Height!=360)throw new Exception("bad geometry");
        if(wheel==0)Clicks++;else Scroll+=wheel;
    }
}
static class IsolationTests {
    static int n;
    static void Assert(bool value,string label){
        if(!value)throw new Exception(label);
        Console.WriteLine("PASS "+(++n)+" "+label);
    }
    static void Reject(Action a,string label){
        try{a();}catch(InvalidOperationException){Assert(true,label);return;}
        throw new Exception("Failed to reject: "+label);
    }
    static string[] List(WindowRegistry r){
        var rows=new JavaScriptSerializer().Deserialize<List<Dictionary<string,object>>>(r.List());
        return rows.ConvertAll(x=>(string)x["id"]).ToArray();
    }
    static void Main(){
        var a=new FakeWindow{Identity="a"};
        var b=new FakeWindow{Identity="b"};
        var items=new List<IWindow>();
        var reg=new WindowRegistry(()=>items);
        Assert(List(reg).Length==0,"start without windows");
        items.Add(a);items.Add(b);
        var ids=List(reg);
        Assert(ids.Length==2&&ids[0]!=ids[1],"same title remains distinct");
        string[] pref={a.Title};
        Assert(!reg.List(pref).Contains("\"preferred\":true"),"no auto-select for duplicate title");
        items.Reverse();
        Assert(List(reg)[0]==ids[0],"z-order does not remap");
        var A=reg.For(ids[0]);var B=reg.For(ids[1]);
        string fa,fb;
        A.View(out fa);B.View(out fb);
        Reject(()=>B.Input(fa+",45,120,0"),"reject A frame on B");
        Reject(()=>A.Input(fb+",45,120,0"),"reject B frame on A");
        Reject(()=>A.Input(fa+",240,80,0"),"bounds");
        Reject(()=>A.Input(fa+",120,88,4"),"wheel limit");
        Reject(()=>reg.For("123"),"unknown window");
        A.Input(fa+",44,124,0");B.Input(fb+",33,155,-2");
        Assert(a.Clicks==1&&a.Scroll==0&&b.Clicks==0&&b.Scroll==-2,"independent click / wheel");
        Reject(()=>A.Input(fa+",44,124,0"),"replayed click");
        Thread.Sleep(1650);
        Reject(()=>B.Input(fb+",33,155,0"),"stale frame");
        B.View(out fb);
        b.Entered=new ManualResetEventSlim(false); b.Resume=new ManualResetEventSlim(false);
        var slow=Task.Run(()=>{string ticket;try{B.View(out ticket);}catch(InvalidOperationException){return true;}return false;});
        Assert(b.Entered.Wait(2000),"frame in progress");
        items.Remove(b);List(reg);b.Resume.Set();
        Assert(reg.List(pref).Contains("\"preferred\":true"),"auto-select unique exact title");
        Assert(!reg.List(new[]{"同名"}).Contains("\"preferred\":true"),"no partial match");
        Assert(slow.Result,"drop late frame after close");
        Reject(()=>reg.For(ids[1]),"retired ID");
        Reject(()=>B.Input(fb+",100,150,0"),"no input to retired window");
        items.Add(b);var ids2=List(reg);
        Assert(ids2[1]!=ids[1]&&ids2[0]==ids[0],"reopened window cannot inherit binding");
        Reject(()=>reg.For(ids2[1]).Input(fb+",55,245,0"),"reopened window rejects previous ticket");
        Assert(a.Clicks==1&&b.Clicks==0,"all rejected actions stayed inert");
    }
}
