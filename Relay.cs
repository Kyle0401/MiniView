using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

sealed class Relay {
    readonly WindowRegistry windows=new WindowRegistry(Mini.Find);
    readonly TcpListener socket = new TcpListener(IPAddress.Loopback,0);
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly string key, host, url;
    readonly byte[] page=Resource("index.html"),js=Resource("viewer.js"),css=Resource("style.css");
    readonly SemaphoreSlim limit = new SemaphoreSlim(12);
    volatile bool closing;
    long last;
    readonly string[] preferred;
    long reportAt=-100000;
    int visibleCount;
    static byte[] Resource(string name) {
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var ms=new MemoryStream()){s.CopyTo(ms);return ms.ToArray();}
    }
    public Relay(string[] names) {
        preferred=names;
        var b=new byte[24];using(var rng=RandomNumberGenerator.Create()){rng.GetBytes(b);}
        key=BitConverter.ToString(b).Replace("-","").ToLowerInvariant();
        socket.ExclusiveAddressUse=true;socket.Start(12);
        host="127.0.0.1:"+((IPEndPoint)socket.LocalEndpoint).Port;
        url="http://"+host+"/#"+key;
        ThreadPool.QueueUserWorkItem(Accept);
    }
    void Accept(object state) {
        while(!closing) {
            try {
                var conn=socket.AcceptTcpClient();
                if(!limit.Wait(0)){conn.Close();continue;}
                ThreadPool.QueueUserWorkItem(Client,conn);
            } catch { if(!closing)Thread.Sleep(100); }
        }
    }
    static void Reply(Stream s,int code,string mime,byte[] data,string headers="") {
        string status=code==200?"OK":code==403?"Forbidden":code==404?"Not Found":"Conflict";
        string h="HTTP/1.1 "+code+" "+status+"\r\nContent-Type: "+mime+
            "\r\nContent-Length: "+data.Length+"\r\nConnection: close\r\nCache-Control: no-store, private\r\n"+
            "Referrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\n"+
            "Cross-Origin-Resource-Policy: same-origin\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'\r\n"+
            headers+"\r\n";
        byte[] head=Encoding.ASCII.GetBytes(h);s.Write(head,0,head.Length);s.Write(data,0,data.Length);
    }
    static void Info(Stream s,int code,string message) { Reply(s,code,"text/plain; charset=utf-8",Encoding.UTF8.GetBytes(message)); }
    static string Get(Dictionary<string,string> fields,string key) { string value;return fields.TryGetValue(key,out value)?value:""; }
    public void Close(){ closing=true;socket.Stop(); }
    void Client(object arg) {
        try {
            using(var c=(TcpClient)arg) {
                c.ReceiveTimeout=3000;c.SendTimeout=3000;c.NoDelay=true;
                using(var s=c.GetStream()) {
                    var raw=new byte[8192];int n=0;
                    while(n<raw.Length) {
                        int read=s.Read(raw,n,raw.Length-n);if(read<=0)return;n+=read;
                        if(n>=4&&raw[n-4]==13&&raw[n-3]==10&&raw[n-2]==13&&raw[n-1]==10)break;
                    }
                    if(n>=raw.Length)return;
                    string[] lines=Encoding.ASCII.GetString(raw,0,n).Split(new[]{"\r\n"},StringSplitOptions.None);
                    var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    for(int i=1;i<lines.Length;i++) {
                        int k=lines[i].IndexOf(':');if(k<=0)continue;
                        fields.Add(lines[i].Substring(0,k).Trim(),lines[i].Substring(k+1).Trim());
                    }
                    if(Get(fields,"Host")!=host){Info(s,403,"Invalid host");return;}
                    if(lines[0]=="GET / HTTP/1.1"){Reply(s,200,"text/html; charset=utf-8",page);return;}
                    if(lines[0]=="GET /viewer.js HTTP/1.1"){Reply(s,200,"application/javascript; charset=utf-8",js);return;}
                    if(lines[0]=="GET /style.css HTTP/1.1"){Reply(s,200,"text/css; charset=utf-8",css);return;}
                    if(!lines[0].StartsWith("POST /")){Info(s,404,"");return;}
                    if(Get(fields,"Origin")!="http://"+host || Get(fields,"X-Session")!=key || Get(fields,"Transfer-Encoding")!="" || Get(fields,"Content-Length")!="0") {
                        Info(s,403,"请使用本次启动生成的完整链接。");return;
                    }
                    Interlocked.Exchange(ref last,clock.ElapsedMilliseconds);
                    if(lines[0]=="POST /stop HTTP/1.1"){Info(s,200,"已停止");Close();return;}
                    try {
                        if(lines[0]=="POST /status HTTP/1.1") {
                            var age=clock.ElapsedMilliseconds-Interlocked.Read(ref reportAt);
                            var number=age>10000?0:Interlocked.CompareExchange(ref visibleCount,0,0);
                            Reply(s,200,"application/json; charset=utf-8",Encoding.ASCII.GetBytes(
                                "{\"displayed\":"+number+",\"recent\":"+(age<=10000?"true":"false")+"}"));
                            return;
                        }
                        if(lines[0]=="POST /windows HTTP/1.1"){
                            int number;
                            if(int.TryParse(Get(fields,"X-Displayed"),out number) && number>=0){
                                Interlocked.Exchange(ref visibleCount,number);
                                Interlocked.Exchange(ref reportAt,clock.ElapsedMilliseconds);
                            }
                            Reply(s,200,"application/json; charset=utf-8",Encoding.UTF8.GetBytes(windows.List(preferred)));return;
                        }
                        if(lines[0]=="POST /view HTTP/1.1") {
                            var channel=windows.For(Get(fields,"X-Window"));
                            string stamp;var bytes=channel.View(out stamp);
                            Reply(s,200,"image/png",bytes,"X-Frame: "+stamp+"\r\nX-Window: "+channel.Id+"\r\n");return;
                        }
                        if(lines[0]=="POST /input HTTP/1.1") {
                            windows.For(Get(fields,"X-Window")).Input(Get(fields,"X-Point"));
                            Info(s,200,"ok");return;
                        }
                        Info(s,404,"");
                    } catch(InvalidOperationException e){Info(s,409,e.Message);}
                    catch(ArgumentException){Info(s,409,"画面变化，请稍后重试。");}
                }
            }
        } catch { } finally {limit.Release();}
    }
    bool Expired() {
        var now=clock.ElapsedMilliseconds;
        return closing || now-Interlocked.Read(ref last)>1200000 || now>14400000;
    }
    void Manual() {
        Application.EnableVisualStyles();
        using(var form=new Form()) {
            form.Text="MiniView 2  ·  微信小程序投屏";form.Font=new Font("Microsoft YaHei UI",10);form.ClientSize=new Size(508,176);
            form.StartPosition=FormStartPosition.CenterScreen;form.FormBorderStyle=FormBorderStyle.FixedDialog;form.MaximizeBox=false;
            var title=new Label{Text="在 Codex 侧边浏览器打开完整链接，再选择微信小程序",AutoSize=true,Location=new Point(18,18)};
            var box=new TextBox{Text=url,ReadOnly=true,Location=new Point(20,49),Width=466};
            var copy=new Button{Text="复制链接",Location=new Point(20,89),Size=new Size(116,34)};
            copy.Click+=delegate{try { Clipboard.SetText(url);copy.Text="已复制"; }catch{box.SelectAll();box.Focus();}};
            var open=new Button{Text="用浏览器打开",Location=new Point(146,89),Size=new Size(138,34)};
            open.Click+=delegate{Process.Start(url);};
            var quit=new Button{Text="停止投屏",Location=new Point(374,89),Size=new Size(112,34)};
            quit.Click+=delegate{form.Close();};
            var note=new Label{Text="仅本机可用。关闭此窗口即停止，最长运行 4 小时。",Location=new Point(18,136),AutoSize=true};
            form.Controls.AddRange(new Control[]{title,box,copy,open,quit,note});
            using(var timer=new System.Windows.Forms.Timer{Interval=600}){timer.Tick+=delegate{if(Expired())form.Close();};timer.Start();Application.Run(form);}
        }
    }
    [STAThread] static int Main(string[] args) {
        bool auto=args.Length>=2 && args[0]=="--session";
        try {
            var names=auto?new List<string>(args).GetRange(2,args.Length-2).ToArray():new string[0];
            Mini.Start();var app=new Relay(names);
            try {
                if(auto) {
                    using(var f=new FileStream(args[1],FileMode.CreateNew,FileAccess.Write,FileShare.Read))
                    using(var writer=new StreamWriter(f)){writer.Write(app.url);}
                    try {while(!app.Expired())Thread.Sleep(450);}
                    finally { if(File.Exists(args[1]) && File.ReadAllText(args[1])==app.url)File.Delete(args[1]); }
                } else app.Manual();
            } finally {app.Close();}
            return 0;
        } catch(Exception e){if(!auto)MessageBox.Show(e.Message,"MiniView 2 · 微信小程序投屏");return 1;}
    }
}
