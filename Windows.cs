using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

// The browser receives an opaque ID, never a native window handle.
// A frame ticket belongs to exactly one window and one captured geometry.
sealed class Channel {
    public readonly string Id=Guid.NewGuid().ToString("N");
    public readonly int Number;
    readonly IWindow target;
    readonly object sync=new object();
    readonly Queue<Ticket> tickets=new Queue<Ticket>();
    readonly Stopwatch clock=Stopwatch.StartNew();
    volatile bool ended;
    sealed class Ticket {
        public string Key=Guid.NewGuid().ToString("N");
        public Size Size;
        public long Time;
    }
    public Channel(IWindow w,int n){target=w;Number=n;}
    public void Retire(){ended=true;}
    void Check(){
        if(ended)throw new InvalidOperationException("原窗口已关闭，请重新选择。");
    }
    public byte[] View(out string stamp) {
        if(!Monitor.TryEnter(sync,750))throw new InvalidOperationException("窗口忙，正在重试。");
        try{
            Check();
            using(var bmp=target.Grab())
            using(var stream=new MemoryStream()) {
                bmp.Save(stream,ImageFormat.Png);
                Check();
                var ticket=new Ticket{Time=clock.ElapsedMilliseconds,Size=bmp.Size};
                tickets.Enqueue(ticket);while(tickets.Count>5)tickets.Dequeue();
                stamp=ticket.Key;
                return stream.ToArray();
            }
        }finally{Monitor.Exit(sync);}
    }
    public void Input(string line){
        var v=line.Split(','); int x,y,w;
        if(v.Length!=4||!int.TryParse(v[1],out x)||!int.TryParse(v[2],out y)||!int.TryParse(v[3],out w))
            throw new InvalidOperationException("无效操作。");
        if(!Monitor.TryEnter(sync,300))throw new InvalidOperationException("窗口忙，请等画面恢复后再操作。");
        try{
            Check();
            Ticket found=null;
            foreach(var t in tickets)if(t.Key==v[0])found=t;
            if(found==null||clock.ElapsedMilliseconds-found.Time>1600)
                throw new InvalidOperationException("画面已变化，请在刷新后操作。");
            if(x<0||y<0||x>=found.Size.Width||y>=found.Size.Height||w< -3||w>3)
                throw new InvalidOperationException("操作超出窗口范围。");
            // A click consumes the frame. Wheel messages may share a frame in a burst.
            if(w==0)tickets.Clear();
            target.Input(found.Size,x,y,w);
        }finally{Monitor.Exit(sync);}
    }
}

sealed class WindowRegistry {
    readonly object sync=new object();
    readonly Func<List<IWindow>> scan;
    readonly Dictionary<string,Channel> byId=new Dictionary<string,Channel>();
    Dictionary<string,Channel> active=new Dictionary<string,Channel>();
    int next;
    public WindowRegistry(Func<List<IWindow>> provider){scan=provider;}
    public string List(string[] names=null) {
        lock(sync) {
            var fresh=new Dictionary<string,Channel>();
            var rows=new SortedDictionary<int,object>();
            var found=scan();
            foreach(var window in found) {
                Channel channel;
                if(!active.TryGetValue(window.Identity,out channel)){
                    channel=new Channel(window,++next);byId.Add(channel.Id,channel);
                }
                fresh[window.Identity]=channel;
                bool preferred=names!=null && Array.IndexOf(names,window.Title)>=0 &&
                    found.FindAll(w=>w.Title==window.Title).Count==1;
                rows[channel.Number]=new {id=channel.Id,number=channel.Number,title=window.Title,minimized=window.Minimized,preferred=preferred};
            }
            foreach(var pair in active)if(!fresh.ContainsKey(pair.Key)){
                pair.Value.Retire();byId.Remove(pair.Value.Id);
            }
            active=fresh;
            return new JavaScriptSerializer().Serialize(rows.Values);
        }
    }
    public Channel For(string key){
        lock(sync){
            Channel ch;
            if(string.IsNullOrEmpty(key)||!byId.TryGetValue(key,out ch))
                throw new InvalidOperationException("窗口已关闭，请从列表重新选择。");
            return ch;
        }
    }
}
