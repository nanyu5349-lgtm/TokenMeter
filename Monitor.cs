using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

class Monitor : Form {
    readonly CodexFeed feed=new CodexFeed();
    readonly Timer timer=new Timer { Interval=1000 };
    readonly NotifyIcon tray=new NotifyIcon { Icon=SystemIcons.Application, Text="Codex Meter 3" };
    readonly Color mint=Color.FromArgb(98,233,191);
    readonly Color muted=Color.FromArgb(171,189,204);
    readonly Panel graph=new Panel();
    readonly float[] series=new float[121];
    Label speed, status, model, output, input, detail, peak, stamp;
    bool busy;
    Label Line(int x,int y,int width,int size,Color color) {
        var label=new Label { Left=x,Top=y,Width=width,Height=size*2+10,
            ForeColor=color,Font=new Font("Microsoft YaHei UI",size),AutoEllipsis=true };
        Controls.Add(label);
        return label;
    }
    CheckBox Toggle(string title,int x,bool initial) {
        var check=new CheckBox { Text=title,Left=x,Top=12,Width=64,Checked=initial,ForeColor=muted };
        Controls.Add(check);
        return check;
    }
    Monitor() {
        Text="Codex Meter 3";
        Font=new Font("Microsoft YaHei UI",9);
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        BackColor=Color.FromArgb(17,26,36);
        ClientSize=new Size(410,348);
        TopMost=true;
        StartPosition=FormStartPosition.Manual;
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=new Point(area.Right-Width-20,area.Top+24);
        Line(16,14,174,10,muted).Text="输出均速   /   近 30 秒";
        var small=Toggle("精简",204,false);
        var fade=Toggle("半透",270,false);
        var pin=Toggle("置顶",336,true);
        small.CheckedChanged+=delegate { ClientSize=new Size(410,small.Checked?116:348); };
        fade.CheckedChanged+=delegate { Opacity=fade.Checked?0.78:1; };
        pin.CheckedChanged+=delegate { TopMost=pin.Checked; };
        speed=Line(14,36,240,22,mint);
        speed.Text="读取中";
        model=Line(254,51,150,9,muted);
        status=Line(17,87,380,9,Color.White);
        graph.SetBounds(19,121,370,66);
        graph.Paint+=DrawChart;
        Controls.Add(graph);
        peak=Line(17,193,382,9,muted);
        output=Line(16,224,385,11,Color.White);
        input=Line(17,255,382,9,muted);
        detail=Line(17,281,382,9,muted);
        stamp=Line(17,313,382,9,muted);
        tray.ContextMenu=new ContextMenu(new [] {
            new MenuItem("显示",delegate { RestoreWindow(); }),
            new MenuItem("退出",delegate { Close(); })
        });
        tray.DoubleClick+=delegate { RestoreWindow(); };
        Resize+=delegate {
            if (WindowState==FormWindowState.Minimized) { tray.Visible=true; Hide(); }
        };
        FormClosed+=delegate { timer.Dispose(); tray.Dispose(); };
        timer.Tick+=delegate { RefreshData(); };
        Shown+=delegate { RefreshData(); timer.Start(); };
    }
    void RestoreWindow() {
        Show();
        WindowState=FormWindowState.Normal;
        tray.Visible=false;
        Activate();
    }
    void DrawChart(object sender,PaintEventArgs e) {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float max=Math.Max(1,series.Max());
        var points=series.Select((v,i)=>new PointF(i*369f/120,63-60*v/max)).ToArray();
        using (var grid=new Pen(Color.FromArgb(44,60,74)))
        using (var line=new Pen(mint,2)) {
            for (int y=3;y<=63;y+=30) g.DrawLine(grid,0,y,369,y);
            g.DrawLines(line,points);
        }
    }
    async void RefreshData() {
        if (busy) return;
        busy=true;
        try {
            await Task.Run((Action)feed.Poll);
            if (IsDisposed) return;
            var now=DateTime.UtcNow;
            var today=feed.Today;
            bool missing=feed.Latest==DateTime.MinValue;
            speed.Text=(missing || feed.Error!=""?"—":feed.Rate(now).ToString("N1"))+" tok/s";
            model.Text=feed.Model;
            status.ForeColor=feed.Quiet>0 || feed.Error!=""?Color.Gold:Color.White;
            status.Text=feed.Error!=""?feed.Error:String.Format("活跃 {0}    ·    60 秒未上报 {1}    ·    启动后 +{2:N0}",feed.Active,feed.Quiet,feed.SinceStart);
            for (int i=0;i<series.Length;i++) series[i]=(float)feed.Rate(now.AddSeconds(i-120));
            graph.Invalidate();
            peak.Text=String.Format("最近 2 分钟                                  观测峰值  {0:N1} tok/s",feed.Peak);
            output.Text=String.Format("今日输出  {0:N0}    含推理  {1:N0}",today.output_tokens,today.reasoning_output_tokens);
            input.Text=String.Format("今日输入  {0:N0}    含缓存  {1:N0}",today.input_tokens,today.cached_input_tokens);
            detail.Text=String.Format("今日输入与输出合计   {0:N0} tokens",today.input_tokens+today.output_tokens);
            stamp.Text=missing?"等待本机会话上报":"最近上报  "+feed.Latest.ToLocalTime().ToString("MM-dd HH:mm:ss")+"    ·    全部本机会话";
        } finally { busy=false; }
    }
    [STAThread] static void Main(string[] args) {
        if (args.Contains("--check")) {
            var feed=new CodexFeed();
            feed.Poll();
            Console.WriteLine("{0} {1} {2} {3} {4} {5} {6}",feed.Model,feed.Latest,feed.Today.output_tokens,feed.Today.input_tokens,feed.Rate(DateTime.UtcNow),feed.Active,feed.Error);
            return;
        }
        Application.EnableVisualStyles();
        Application.Run(new Monitor());
    }
}
