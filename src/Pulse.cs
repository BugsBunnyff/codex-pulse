using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CodexPulse {
    internal sealed class Pulse : Form {
        static readonly string Folder=AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
        static readonly string Prefs=Path.Combine(Folder,"window.ini");
        static readonly Color Line=Color.FromArgb(215,219,224);
        static readonly Color Shade=Color.FromArgb(239,242,245);
        readonly Catalog catalog=new Catalog(Home);
        readonly Focus focus=new Focus();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=1500 };
        readonly ToolTip tips=new ToolTip { InitialDelay=300, ReshowDelay=100, AutoPopDelay=15000 };
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly System.Windows.Forms.Timer animation=new System.Windows.Forms.Timer { Interval=10 };
        readonly System.Diagnostics.Stopwatch motion=new System.Diagnostics.Stopwatch();
        readonly int[] statusEdges=new int[3];
        readonly Bitmap icons;
        readonly Font regular, strong, big, small, medium;
        bool showingTools;
        double reveal,from;
        int hot=-1,pressed=-1;
        readonly float scale;
        FileSystemWatcher watcher;
        DateTime nextScan;
        bool busy,compact,expanded,dragging;
        int dirty=1;
        string locked="", lastKey="", currentHover="";
        Point start, original;
        Snapshot view=new Snapshot();
        const int ContentWidth=510, MiniHeight=44, NormalHeight=94, DetailHeight=368;
        const int RailInset=8, VerticalRail=38, HorizontalRail=94;
        static readonly string[] MiniTitles={"Context used (left)","User turns","Weekly limit (left)"};
        readonly int[] miniLabels=new int[3], miniValues=new int[3];
        int miniWidth;
        static readonly Color InputColor=Color.FromArgb(46,105,206), OutputColor=Color.FromArgb(228,116,36);

        // The renderer only sees a complete snapshot of a single session.
        sealed class Snapshot {
            internal string Name="—",Context="—",Turns="—",Week="—",Model="—",Effort="—",State="Loading",Count="—",
                Usage="—",Reset="",Reduction="—",Total="—",InputText="Input  —",OutputText="Output  —",Cached="",HitRate="—";
            internal string Health="—",Frequency="—",After="—",Reason="—",HealthTip="",AfterTip="",FrequencyTip="";
            internal Glyph Badge=Glyph.CircleQuestionMark;
            internal double ContextUsed=-1,WeeklyLeft=-1,InputShare=-1;
            internal List<KeyValuePair<string,string>> Limits=new List<KeyValuePair<string,string>>();
        }
        static string N(long n) { return n.ToString("N0",CultureInfo.InvariantCulture); }
        static string ResetText(Quota q) {
            if (q==null || q.Reset==0) return "";
            if (q.Expired) return "Awaiting new usage data";
            return "Resets "+q.ResetTime.ToString("MMM d, HH:mm",CultureInfo.InvariantCulture);
        }
        static string EffortName(string effort) {
            if (String.IsNullOrEmpty(effort)) return "—";
            if (effort=="xhigh") return "Extra high";
            return Char.ToUpperInvariant(effort[0])+effort.Substring(1);
        }
        static string UsedAndRemaining(double usedPercent) {
            int used=(int)Math.Round(Math.Min(100,Math.Max(0,usedPercent)),MidpointRounding.AwayFromZero);
            return used+"% ("+(100-used)+"%)";
        }
        static string Share(double value) {
            if (value>0 && value<.00005) return "<0.01%";
            if (value<1 && value>.99995) return ">99.99%";
            return (100*value).ToString("0.##",CultureInfo.InvariantCulture)+"%";
        }
        static Snapshot ReadView(Session s,Session account) {
            var v=new Snapshot();
            if (s==null) { v.State="No session"; return v; }
            v.Name=s.Title;
            v.State=!s.Active?"Idle":(DateTime.Now-s.Modified).TotalMinutes>10?"Unknown":"Running";
            if (!String.IsNullOrEmpty(s.Model))
                v.Model=s.Model.Replace("gpt-","GPT-").Replace("-astra"," Astra").Replace("-codex"," Codex");
            v.Effort=EffortName(s.Effort);
            v.Turns=N(s.Questions);
            v.Count=N(s.Compactions);
            var health=s.Health;
            HealthLevel level=health.Evaluate(s.Questions,s.Compactions,out v.Reason);
            v.Health=level==HealthLevel.Restart?"Restart recommended":level.ToString();
            v.Badge=level==HealthLevel.Restart?Glyph.Restart:level==HealthLevel.Degraded?Glyph.Degraded:
                level==HealthLevel.Fair?Glyph.Fair:Glyph.Healthy;
            v.Frequency=health.Frequency(s.Questions);
            v.FrequencyTip=s.Questions<20?"Rated after 20 user turns.":"Compactions in the last 20 user turns: 2 fair, 3 degraded, 5 restart.";
            v.AfterTip="First changed usage after compaction / context window at that time.";
            if (health.WindowAfter>0) {
                v.After=N(health.TokensAfter)+" / "+N(health.WindowAfter)+"    "+Share(health.TokensAfter/(double)health.WindowAfter);
                if (s.Pending) v.After+="  (previous)";
            } else if (s.Pending) v.After="Pending";
            v.HealthTip="Session health: "+v.Health+"\n"+v.Reason+"\n"+
                "User turns: "+v.Turns+"    Compactions: "+v.Count+"\n"+
                "Frequency: "+v.Frequency+"\nPost-compaction usage: "+v.After+"\n"+
                "Consider a new chat at 15% after compaction, 251 turns, 21 compactions or 5 in 20 turns.";
            if (s.Window>0 && s.Context>0 && !s.Pending) {
                v.ContextUsed=Math.Max(0,Math.Min(1,s.Used/100.0));
                v.Context=UsedAndRemaining(s.Used);
                v.Usage=N(s.Context)+" / "+N(s.Window)+" tokens";
            } else if (s.Pending) v.Usage="Awaiting usage after compaction";
            var week=account==null?null:account.Limits.FirstOrDefault(q=>q.Minutes==10080);
            if (week!=null && !week.Expired) {
                v.Week=UsedAndRemaining(100-week.Remaining);
                v.WeeklyLeft=Math.Min(1,Math.Max(0,week.Remaining/100.0));
            }
            v.Reset=ResetText(week);
            if (s.Compactions>0) {
                v.Reduction=s.Reduction;
                if (!s.Pending && s.Before>0 && s.After>0)
                    v.Reduction=N(s.Before)+" → "+N(s.After)+" tokens    "+s.Reduction;
            }
            if (s.Total>0) v.Total=N(s.Total);
            // Cached tokens are part of input, not a third segment.
            double sum=(double)s.Input+s.Output;
            if (sum>0) {
                v.InputShare=s.Input/sum;
                v.InputText="Input   "+N(s.Input)+"  ("+Share(v.InputShare)+")";
                v.OutputText="Output   "+N(s.Output)+"  ("+Share(s.Output/sum)+")";
                if (s.Input>0) {
                    v.HitRate=Share((double)s.Cached/s.Input);
                    v.Cached="Cached input: "+N(s.Cached)+" / "+N(s.Input)+" tokens";
                }
            }
            if (account!=null) foreach(var q in account.Limits) {
                if (q.Minutes==10080) continue;
                string reset=ResetText(q);
                v.Limits.Add(new KeyValuePair<string,string>(q.Label+" limit remaining",q.Percent+(reset==""?"":"    "+reset)));
            }
            return v;
        }

        int D(double value) { return (int)Math.Round(scale*value); }
        Rectangle R(int x,int y,int w,int h) { return new Rectangle(D(x),D(y),D(x+w)-D(x),D(y+h)-D(y)); }
        static GraphicsPath Round(Rectangle bounds,int radius) {
            var path=new GraphicsPath();
            int d=Math.Min(radius*2,Math.Min(bounds.Width,bounds.Height));
            if (d<2) { path.AddRectangle(bounds); return path; }
            path.AddArc(bounds.Left,bounds.Top,d,d,180,90);
            path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
            path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
            path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }
        void Pill(Graphics g,Rectangle rect,Color color,int radius) {
            using (var shape=Round(rect,D(radius)))
            using (var brush=new SolidBrush(color)) g.FillPath(brush,shape);
        }
        void Label(Graphics g,string text,int x,int y,int w,int h,Font font,bool right=false) {
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter
                |TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.PreserveGraphicsClipping;
            if (right) flags|=TextFormatFlags.Right;
            TextRenderer.DrawText(g,text,font,R(x,y,w,h),Color.Black,flags);
        }
        void TokenBar(Graphics g,int y) {
            var bounds=R(16,y,ContentWidth-32,5);
            using(var path=Round(bounds,D(3)))
            using(var input=new SolidBrush(InputColor))
            using(var output=new SolidBrush(OutputColor)) {
                var state=g.Save();
                g.SetClip(path,CombineMode.Intersect);
                if (view.InputShare<0) {
                    using(var empty=new SolidBrush(Shade)) g.FillRectangle(empty,bounds);
                } else {
                    int split=(int)Math.Round(bounds.Width*view.InputShare);
                    // Keep tiny nonzero shares visible through the rounded end cap.
                    if (view.InputShare>0 && view.InputShare<1)
                        split=Math.Max(D(3),Math.Min(bounds.Width-D(3),split));
                    g.FillRectangle(input,bounds.Left,bounds.Top,split,bounds.Height);
                    g.FillRectangle(output,bounds.Left+split,bounds.Top,bounds.Width-split,bounds.Height);
                }
                g.Restore(state);
                g.FillEllipse(input,R(16,y+19,7,7));
                int outputX=ContentWidth-16-TextWidth(g,view.OutputText,small);
                g.FillEllipse(output,R(outputX-13,y+19,7,7));
            }
            Label(g,view.InputText,29,y+11,236,22,small);
            Label(g,view.OutputText,274,y+11,ContentWidth-290,22,small,true);
        }
        int TextWidth(Graphics g,string value,Font font) {
            int pixels=TextRenderer.MeasureText(g,value,font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
            return (int)Math.Ceiling(pixels/scale);
        }
        void DrawGlyph(Graphics g,Glyph glyph,int x,int y) {
            int size=icons.Height;
            g.DrawImage(icons,R(x,y,18,18),(int)glyph*size,0,size,size,GraphicsUnit.Pixel);
        }
        void StatusIcons(Graphics g) {
            // Space complete icon/value pairs independently of the three metrics above.
            Glyph activity=view.State=="Running"?Glyph.CirclePlay:view.State=="Idle"?Glyph.CirclePause:Glyph.CircleQuestionMark;
            var symbols=new[]{Glyph.Cpu,activity,Glyph.FoldVertical,view.Badge};
            string model=view.Model+(view.Effort=="—"?"":" "+view.Effort);
            string[] values={model,view.State,view.Count,view.Health};
            int[] widths=values.Select(v=>TextWidth(g,v,regular)+1).ToArray();
            // Reserve space for the complete recommendation, even with long model variants.
            widths[0]=Math.Min(widths[0],ContentWidth-32-4*24-3*9-widths[1]-widths[2]-widths[3]);
            int free=ContentWidth-32-4*24-widths.Sum();
            int x=16;
            for (int i=0;i<4;i++) {
                DrawGlyph(g,symbols[i],x,65);
                Label(g,values[i],x+24,62,widths[i],24,regular);
                x+=24+widths[i];
                if (i<3) {
                    int gap=free*(i+1)/3-free*i/3;
                    statusEdges[i]=D(x+gap/2);
                    x+=gap;
                }
            }
        }
        void DetailRow(Graphics g,string name,string value,int y,Font valueFont=null) {
            Label(g,name,16,y,165,26,regular);
            Label(g,value,184,y,ContentWidth-200,26,valueFont??strong,true);
        }
        void Metric(Graphics g,int column,string title,string value) {
            // Anchor the captions at left, center and right; only the values follow their right edge.
            int width=TextWidth(g,title,regular);
            int right=column==0?16+width:column==1?(ContentWidth+width)/2:ContentWidth-16;
            Label(g,title,right-width-4,5,width+4,22,regular,true);
            Label(g,value,right-155,25,155,26,big,true);
        }
        string MiniValue(int index) {
            return index==0?view.Context:index==1?view.Turns:view.Week;
        }
        // Measure only on data or mode changes, never during toolbar animation.
        void MeasureCompact() {
            const int margin=14, labelGap=7, groupGap=21;
            int x=margin;
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) {
                for(int i=0;i<MiniTitles.Length;i++) {
                    if (i>0) x+=groupGap;
                    miniLabels[i]=x;
                    x+=TextWidth(g,MiniTitles[i],small)+labelGap;
                    miniValues[i]=x;
                    x+=TextWidth(g,MiniValue(i),strong);
                }
            }
            miniWidth=x+margin;
        }
        void StatusBackground(Graphics g) {
            var band=new Rectangle(0,D(49),Math.Min(Width,D(DividerX)),Height-D(49));
            var gray=Color.FromArgb(241,243,246);
            using(var fill=new LinearGradientBrush(band,Color.White,gray,90f)) {
                fill.InterpolationColors=new ColorBlend {
                    Colors=new[]{Color.White,gray,gray,Color.FromArgb(248,249,251)},
                    Positions=new[]{0f,(float)D(14)/band.Height,1f-(float)D(11)/band.Height,1f}
                };
                g.FillRectangle(fill,band);
            }
        }
        void Header(Graphics g) {
            if (compact) {
                for (int i=0;i<MiniTitles.Length;i++) {
                    int end=i+1<MiniTitles.Length?miniLabels[i+1]:miniWidth;
                    Label(g,MiniTitles[i],miniLabels[i],0,miniValues[i]-miniLabels[i],MiniHeight,small);
                    Label(g,MiniValue(i),miniValues[i],0,end-miniValues[i],MiniHeight,strong);
                }
                return;
            }
            Metric(g,0,"Context used (remaining)",view.Context);
            Metric(g,1,"User turns",view.Turns);
            Metric(g,2,"Weekly limit (remaining)",view.Week);
            StatusBackground(g);
            StatusIcons(g);
        }
        void Details(Graphics g) {
            using(var pen=new Pen(Line)) {
                g.DrawLine(pen,D(16),D(255),D(ContentWidth-16),D(255));
            }
            Label(g,"Session",16,103,82,26,regular);
            Label(g,view.Name,100,103,ContentWidth-116,26,small,true);
            DetailRow(g,"Last context reduction",view.Reduction,133);
            DetailRow(g,"Post-compaction usage",view.After,163);
            DetailRow(g,"Compaction frequency",view.Frequency,193);
            DetailRow(g,"Health factors",view.Reason,223,small);
            DetailRow(g,"Total tokens",view.Total,264,medium);
            TokenBar(g,296);
            DetailRow(g,"Input cache hit rate",view.HitRate,331,medium);
            int y=361;
            foreach (var row in view.Limits) {
                DetailRow(g,row.Key,row.Value,y);
                y+=26;
            }
        }
        void PaintPanel(Graphics g) {
            g.Clear(Color.White);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Header(g);
            if (expanded) Details(g);
            if (reveal>0) Toolbar(g);
            using(var outline=Round(new Rectangle(0,0,Width-1,Height-1),D(12)))
            using(var pen=new Pen(Line,Math.Max(1,scale))) g.DrawPath(pen,outline);
        }
        protected override void OnPaint(PaintEventArgs e) { PaintPanel(e.Graphics); }
        int BaseWidth { get { return compact?miniWidth:ContentWidth; } }
        int RailWidth { get { return RailInset+(compact?HorizontalRail:VerticalRail); } }
        int DividerX { get { return BaseWidth+RailInset; } }
        enum Tool { Size, Details, Settings, Pin, Sessions, Refresh, Exit }
        static readonly Tool[] BasicTools={Tool.Size,Tool.Details,Tool.Settings};
        static readonly Tool[] DetailTools={Tool.Size,Tool.Details,Tool.Pin,Tool.Sessions,Tool.Refresh,Tool.Exit};
        Tool[] Tools { get { return expanded?DetailTools:BasicTools; } }
        int ToolY(int index) {
            if (compact) return 8;
            if (index<4) return 4+29*index;
            return DetailHeight+26*view.Limits.Count-35-(DetailTools.Length-1-index)*30;
        }
        Rectangle ToolRect(int index) {
            return R(DividerX+(compact?4+29*index:5),ToolY(index),28,28);
        }
        int ToolAt(Point point) {
            if (reveal<.99) return -1;
            for (int i=0;i<Tools.Length;i++) if (ToolRect(i).Contains(point)) return i;
            return -1;
        }
        string ToolName(int i) {
            switch (Tools[i]) {
                case Tool.Size: return compact?"Standard mode":"Compact mode";
                case Tool.Details: return expanded?"Hide details":"Show details";
                case Tool.Pin: return TopMost?"Unpin":"Always on top";
                case Tool.Sessions: return "Select session";
                case Tool.Refresh: return "Refresh";
                case Tool.Exit: return "Exit Codex Pulse";
                default: return "Settings";
            }
        }
        Glyph ToolIcon(Tool tool) {
            switch (tool) {
                case Tool.Size: return compact?Glyph.Maximize2:Glyph.Minimize2;
                case Tool.Details: return expanded?Glyph.ChevronUp:Glyph.ChevronDown;
                case Tool.Pin: return TopMost?Glyph.PinFilled:Glyph.Pin;
                case Tool.Sessions: return Glyph.MessagesSquare;
                case Tool.Refresh: return Glyph.RefreshCw;
                case Tool.Exit: return Glyph.Power;
                default: return Glyph.Settings2;
            }
        }
        void Toolbar(Graphics g) {
            var state=g.Save();
            g.SetClip(new Rectangle(D(BaseWidth),0,Width-D(BaseWidth),Height),CombineMode.Intersect);
            using(var pen=new Pen(Line))
                g.DrawLine(pen,D(DividerX),D(8),D(DividerX),Height-D(8));
            g.TranslateTransform((float)((1-reveal)*D(12)),0);
            for (int i=0;i<Tools.Length;i++) {
                var rect=ToolRect(i);
                if (i==hot) Pill(g,rect,Color.FromArgb(225,229,235),7);
                var symbol=ToolIcon(Tools[i]);
                DrawGlyph(g,symbol,DividerX+(compact?9+29*i:10),ToolY(i)+5);
            }
            g.Restore(state);
        }
        void ResizePanel() {
            int h=compact?MiniHeight:expanded?DetailHeight+26*view.Limits.Count:NormalHeight;
            int width=D(BaseWidth+RailWidth*reveal);
            if (Width==width && Height==D(h)) return;
            ClientSize=new Size(width,D(h));
            using(var path=Round(new Rectangle(0,0,Width,Height),D(12))) {
                var old=Region;
                Region=new Region(path);
                if (old!=null) old.Dispose();
            }
        }
        void LayoutPanel() {
            if (compact) MeasureCompact();
            ResizePanel();
            Clamp();
            Invalidate();
        }
        void Clamp() {
            var a=Screen.FromControl(this).WorkingArea;
            // Reserve room at the screen edge, not in the visible panel.
            Left=Math.Max(a.Left,Math.Min(a.Right-D(BaseWidth+RailWidth),Left));
            Top=Math.Max(a.Top,Math.Min(a.Bottom-Height,Top));
        }
        void RevealTools(bool show) {
            if (show==showingTools) return;
            showingTools=show;
            from=reveal;
            motion.Restart();
            if (!show) SetHot(-1);
            animation.Start();
        }
        void FinishMotion() {
            animation.Stop();
            motion.Stop();
            reveal=showingTools?1:0;
            ResizePanel();
            if (showingTools) SetHot(ToolAt(PointToClient(Cursor.Position)));
            Invalidate();
        }
        void Animate(object sender,EventArgs e) {
            double ms=motion.Elapsed.TotalMilliseconds;
            // Brief exit grace avoids flicker when crossing the rounded edge.
            double t=showingTools?ms/165:(ms-80)/135;
            if (t<0) return;
            if (t>=1) { FinishMotion(); return; }
            double target=showingTools?1:0;
            reveal=target+(from-target)*Math.Pow(1-t,2);
            ResizePanel();
        }
        void SetHot(int index) {
            if (hot==index) return;
            hot=index;
            Cursor=index<0?Cursors.Default:Cursors.Hand;
            Invalidate();
        }
        void CheckHover() {
            if (!menu.Visible && !Capture && Opacity>0)
                RevealTools(ClientRectangle.Contains(PointToClient(Cursor.Position)));
        }
        protected override void OnMouseEnter(EventArgs e) {
            base.OnMouseEnter(e);
            if (Opacity>0) RevealTools(true);
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if (Opacity>0 && !Capture && !menu.Visible) RevealTools(false);
        }
        void Save() {
            try { File.WriteAllLines(Prefs,new[]{Left.ToString(),Top.ToString(),TopMost.ToString(),compact.ToString(),locked}); }
            catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
        void Restore() {
            var a=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(a.Right-D(ContentWidth+RailInset+VerticalRail+20),a.Top+D(20));
            TopMost=true;
            try {
                if (!File.Exists(Prefs)) return;
                var lines=File.ReadAllLines(Prefs);
                if (lines.Length<5) return;
                int x,y;
                if (int.TryParse(lines[0],out x)&&int.TryParse(lines[1],out y)) Location=new Point(x,y);
                TopMost=lines[2]!="False";
                compact=lines[3]=="True";
                locked=lines[4];
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        void RefreshUsage() {
            Interlocked.Exchange(ref dirty,1);
            lastKey="";
            BeginInvoke((Action)Tick);
        }
        void TogglePin() {
            TopMost=!TopMost;
            if (Opacity>0) Save();
            Invalidate();
        }
        void ClickIcon(int i) {
            switch (Tools[i]) {
                case Tool.Exit: Close(); return;
                case Tool.Refresh: RefreshUsage(); return;
                case Tool.Settings: ShowMenu(); return;
                case Tool.Sessions: ShowMenu(true); return;
                case Tool.Pin:
                    TogglePin();
                    currentHover=ToolName(i);
                    tips.SetToolTip(this,currentHover);
                    return;
                case Tool.Size: compact=!compact; expanded=false; break;
                case Tool.Details: compact=false; expanded=!expanded; break;
            }
            LayoutPanel();
            CheckHover();
            SetHot(ToolAt(PointToClient(Cursor.Position)));
            Save();
        }
        void Choose(string id) {
            locked=id;
            lastKey="";
            Save();
            BeginInvoke((Action)Tick);
        }
        static void AddItem(ToolStripItemCollection items,string name,Action action,bool check=false) {
            var item=new ToolStripMenuItem(name.Replace("&","&&")) { Checked=check };
            item.Click+=(s,e)=>action();
            items.Add(item);
        }
        void AddSessions(ToolStripItemCollection items) {
            foreach (var item in catalog.All) {
                string id=item.Id;
                string text=item.Title;
                AddItem(items,text.Length>27?text.Substring(0,26)+"…":text,()=>Choose(id),locked==id);
            }
        }
        void BuildMenu(bool sessionsOnly) {
            while (menu.Items.Count>0) menu.Items[0].Dispose();
            if (!sessionsOnly) {
                AddItem(menu.Items,"Always on top",TogglePin,TopMost);
                menu.Items.Add(new ToolStripSeparator());
            }
            AddItem(menu.Items,"Automatic session selection",()=>Choose(""),locked=="");
            if (sessionsOnly) {
                if (catalog.All.Length>0) menu.Items.Add(new ToolStripSeparator());
                AddSessions(menu.Items);
                return;
            }
            var sessions=new ToolStripMenuItem("Select session");
            AddSessions(sessions.DropDownItems);
            menu.Items.Add(sessions);
            if (!expanded) {
                menu.Items.Add(new ToolStripSeparator());
                AddItem(menu.Items,"Refresh",RefreshUsage);
                AddItem(menu.Items,"Exit Codex Pulse",Close);
            }
        }
        void ShowMenu(bool sessionsOnly=false) {
            BuildMenu(sessionsOnly);
            if (sessionsOnly) {
                var button=ToolRect(Array.IndexOf(DetailTools,Tool.Sessions));
                menu.Show(this,new Point(button.Left-D(4),button.Top),ToolStripDropDownDirection.BelowLeft);
            } else menu.Show(this,new Point(Width-D(145),D(36)));
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if (e.Button==MouseButtons.Right) { ShowMenu(); return; }
            if (e.Button!=MouseButtons.Left) return;
            pressed=ToolAt(e.Location);
            start=Cursor.Position;
            original=Location;
            dragging=false;
            Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            if (Capture && e.Button==MouseButtons.Left) {
                var pt=Cursor.Position;
                if (Math.Abs(pt.X-start.X)+Math.Abs(pt.Y-start.Y)>4) dragging=true;
                if (dragging) Location=new Point(original.X+pt.X-start.X,original.Y+pt.Y-start.Y);
                return;
            }
            SetHot(ToolAt(e.Location));
            string tip;
            if (hot>=0) tip=ToolName(hot);
            else if (e.X>=D(BaseWidth)) tip="";
            else if (compact || e.Y<D(55)) {
                if (e.X<D(compact?miniLabels[1]-10:183)) tip="Context used (remaining): "+view.Usage;
                else if (e.X<D(compact?miniLabels[2]-10:ContentWidth-183)) tip="User-initiated turns, excluding automatic continuations";
                else tip="Weekly limit remaining: "+view.Week+(view.Reset==""?"":"\n"+view.Reset);
            } else if (e.Y<D(94)) {
                tip=e.X<statusEdges[0]?"Model: "+view.Model+"\nReasoning effort: "+view.Effort:
                    e.X<statusEdges[1]?"Status: "+view.State:e.X<statusEdges[2]?"Compactions: "+view.Count:view.HealthTip;
            } else if (e.Y<D(132)) tip=view.Name;
            else if (e.Y<D(165)) tip="Estimated reduction at the last compaction: "+view.Reduction;
            else if (e.Y<D(192)) tip=view.AfterTip;
            else if (e.Y<D(222)) tip=view.FrequencyTip;
            else if (e.Y<D(255)) tip=view.HealthTip;
            else if (e.Y<D(361)) tip=view.Cached;
            else tip="";
            if (tip!=currentHover) { currentHover=tip; tips.SetToolTip(this,tip); }
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if (e.Button!=MouseButtons.Left) return;
            Capture=false;
            if (dragging) { dragging=false; Clamp(); Save(); }
            else if (e.Clicks<=1 && pressed==ToolAt(e.Location)) {
                if (pressed>=0) ClickIcon(pressed);
                else if (e.X<D(BaseWidth)) ClickIcon(1);
            }
            pressed=-1;
            if (!IsDisposed) CheckHover();
        }
        void Watch() {
            string path=Path.Combine(Home,"sessions");
            if (!Directory.Exists(path)) return;
            try {
                watcher=new FileSystemWatcher(path,"*.jsonl") { IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size };
                watcher.Changed+=(s,e)=>catalog.Notify(e.FullPath);
                watcher.Created+=(s,e)=>Interlocked.Exchange(ref dirty,1);
                watcher.Deleted+=(s,e)=>Interlocked.Exchange(ref dirty,1);
                watcher.Renamed+=(s,e)=>Interlocked.Exchange(ref dirty,1);
                watcher.Error+=(s,e)=>Interlocked.Exchange(ref dirty,1);
                watcher.EnableRaisingEvents=true;
            } catch (IOException) { StopWatcher(); } catch (UnauthorizedAccessException) { StopWatcher(); }
        }
        void StopWatcher() { if (watcher!=null) { watcher.Dispose(); watcher=null; } }
        void Tick() {
            if (busy || menu.Visible || dragging || IsDisposed) return;
            busy=true;
            string selected=locked;
            bool watched=watcher!=null;
            System.Threading.Tasks.Task.Run(()=>{
                string title=selected==""?focus.Title():"";
                if (Interlocked.Exchange(ref dirty,0)!=0 || DateTime.UtcNow>=nextScan) {
                    catalog.Scan();
                    nextScan=DateTime.UtcNow.AddSeconds(watched?30:3);
                } else catalog.Update();
                catalog.SetFocus(title);
            }).ContinueWith(t=>{
                busy=false;
                if (IsDisposed) return;
                if (t.IsFaulted) {
                    view.State="Read error";
                    System.Diagnostics.Debug.WriteLine(t.Exception.GetBaseException());
                    lastKey="";
                    Interlocked.Exchange(ref dirty,1);
                    Invalidate();
                    return;
                }
                if (selected!=locked) return;
                var s=catalog.Select(locked);
                var account=catalog.Account;
                string key=(s==null?"none":s.Id+":"+s.Offset+":"+s.Title)+":"+catalog.FocusId+":"+DateTime.Now.Ticks/TimeSpan.TicksPerMinute+
                    ":"+(account==null?0:account.LastLimit.Ticks);
                if (key==lastKey) return;
                lastKey=key;
                view=ReadView(s,account);
                LayoutPanel();
            },System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        Pulse() {
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            Text="Codex Pulse";
            DoubleBuffered=true;
            ResizeRedraw=true;
            BackColor=Color.White;
            ForeColor=Color.Black;
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) scale=g.DpiX/96f;
            regular=new Font("Segoe UI",13*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            small=new Font("Segoe UI",12*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            strong=new Font("Segoe UI",13*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            big=new Font("Segoe UI",18*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            medium=new Font("Segoe UI Semibold",14*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            icons=Lucide.Load(scale);
            animation.Tick+=Animate;
            menu.Closed+=(s,e)=>CheckHover();
            Restore();
            LayoutPanel();
            timer.Tick+=(s,e)=>Tick();
            Shown+=(s,e)=>{ if (Opacity>0) { Watch(); Tick(); timer.Start(); } };
            FormClosed+=(s,e)=>{ timer.Stop(); StopWatcher(); if(Opacity>0) Save(); };
        }
        protected override void Dispose(bool disposing) {
            if (disposing) {
                timer.Dispose();
                animation.Dispose();
                icons.Dispose();
                medium.Dispose();
                StopWatcher();
                menu.Dispose();
                tips.Dispose();
                regular.Dispose(); small.Dispose(); big.Dispose(); strong.Dispose();
            }
            base.Dispose(disposing);
        }
        void Export(string file,bool mini,bool open,bool hover=false) {
            reveal=hover?1:0;
            compact=mini;
            expanded=open;
            LayoutPanel();
            using(var image=new Bitmap(Width,Height)) {
                DrawToBitmap(image,ClientRectangle);
                image.Save(Path.Combine(Folder,file),ImageFormat.Png);
            }
        }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr handle,int flag);
        static string Resources() {
            using(var proc=System.Diagnostics.Process.GetCurrentProcess()) {
                return String.Format("workingMiB={0:F1} privateMiB={1:F1} managedMiB={2:F1} GDI={3} USER={4} handles={5}",
                    proc.WorkingSet64/1048576d,proc.PrivateMemorySize64/1048576d,GC.GetTotalMemory(false)/1048576d,
                    GetGuiResources(proc.Handle,0),GetGuiResources(proc.Handle,1),proc.HandleCount);
            }
        }
        void TestToolbar() {
            for (int mode=0;mode<3;mode++) {
                compact=mode==1;
                expanded=mode==2;
                LayoutPanel();
                int closedWidth=Width, frames=0;
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                foreach(bool open in new[]{true,false}) {
                    RevealTools(open);
                    int previous=Width;
                    while (animation.Enabled && elapsed.ElapsedMilliseconds<2000) {
                        Application.DoEvents();
                        if (Width!=previous) {
                            if (open!=(Width>previous)) throw new Exception("Toolbar reversed unexpectedly");
                            frames++;
                            previous=Width;
                            Update();
                        }
                        Thread.Sleep(1);
                    }
                    if (animation.Enabled || Width!=(open?D(BaseWidth+RailWidth):closedWidth))
                        throw new Exception("Toolbar did not settle");
                    for (int i=0;i<(expanded?6:3);i++) {
                        var r=ToolRect(i);
                        if (ToolAt(new Point(r.Left+r.Width/2,r.Top+r.Height/2))!=(open?i:-1))
                            throw new Exception("Toolbar hit test");
                    }
                }
                if (frames<2) throw new Exception("No intermediate animation frames");
                File.AppendAllText(Path.Combine(Folder,"stress.txt"),String.Format(
                    "mode={0} resizeFrames={1} openCloseMs={2} timerRunning={3}\r\n",
                    mode,frames,elapsed.ElapsedMilliseconds,animation.Enabled));
            }
        }
        void Test(bool stress) {
            Check.Run(Folder);
            locked="";
            var clock=System.Diagnostics.Stopwatch.StartNew();
            // Only render synthetic data. Tests must work on a clean PC without any Codex history.
            var s=new Session { Id="example",Name="Review the search index",Model="gpt-5-codex",Effort="high",
                Questions=42,Compactions=2,Context=91200,Window=240000,Before=212000,After=15600,
                Input=1720000,Cached=1410400,Output=280000,Total=2000000,Active=true,
                Modified=DateTime.Now,LastLimit=DateTime.Now };
            s.Health.RecordUsage(s.After,s.Window);
            s.Health.RecordCompaction();
            s.Limits.Add(new Quota {Minutes=10080,Remaining=76});
            catalog.All=new[]{s,new Session {Id="second",Name="Test the parser",Model="gpt-5",Effort="medium",Questions=12}};
            view=ReadView(s,catalog.Account);
            var synthetic=new Session();
            synthetic.Limits.Add(new Quota {Minutes=300,Remaining=88});
            if (ReadView(s,synthetic).Week!="—") throw new Exception("Weekly fallback");
            synthetic.Limits.Add(new Quota {Minutes=10080,Remaining=42});
            if (ReadView(s,synthetic).Week!="58% (42%)" || UsedAndRemaining(3)!="3% (97%)" ||
                UsedAndRemaining(100)!="100% (0%)" || UsedAndRemaining(0)!="0% (100%)") throw new Exception("Weekly selection");
            var sample=new Session { Context=94,Window=100,Total=400,Input=300,Output=100,Cached=180,
                Compactions=2,Before=80,After=20,Effort="xhigh" };
            var sampleView=ReadView(sample,synthetic);
            if (sampleView.Context!="94% (6%)" || sampleView.WeeklyLeft!=.42 || sampleView.InputShare!=.75 || sampleView.HitRate!="60%" ||
                sampleView.Count!="2" || !sampleView.Reduction.Contains("75%") || sampleView.Effort!="Extra high")
                throw new Exception("Summary and token breakdown");
            sample.Pending=true;
            if (ReadView(sample,null).ContextUsed!=-1 || ReadView(new Session(),null).InputShare!=-1)
                throw new Exception("Unavailable data must not render as zero");
            string stats=String.Format("sessions={0} id={1} questions={2} compactions={3} before={4} after={5} context={6} window={7} total={8} ms={9}",
                catalog.All.Length,s.ShortId,s.Questions,s.Compactions,s.Before,s.After,s.Context,s.Window,s.Total,clock.ElapsedMilliseconds);
            ShowInTaskbar=false;
            Opacity=0;
            Show();
            timer.Stop();
            Export("preview.png",false,false);
            Export("detail.png",false,true);
            Export("mini.png",true,false);
            Export("hover.png",false,false,true);
            Export("mini-hover.png",true,false,true);
            Export("detail-hover.png",false,true,true);
            bool pinned=TopMost;
            ClickIcon(Array.IndexOf(DetailTools,Tool.Pin));
            if (TopMost==pinned || ToolIcon(Tool.Pin)!=(TopMost?Glyph.PinFilled:Glyph.Pin))
                throw new Exception("Pin toggle");
            TogglePin();
            BuildMenu(true);
            if (menu.Items.Count!=catalog.All.Length+2 || !menu.Items[0].Text.StartsWith("Automatic"))
                throw new Exception("Direct session menu");
            reveal=0;
            if (stress) {
                var file=Path.Combine(Folder,"stress.txt");
                File.WriteAllText(file,stats+Environment.NewLine);
                TestToolbar();
                Check.Stress(Folder);
                using (var image=new Bitmap(D(ContentWidth+HorizontalRail+RailInset),D(500))) {
                    for(int i=1;i<=5000;i++) {
                        var current=catalog.All[i%catalog.All.Length];
                        catalog.SetFocus(current.Name);
                        view=ReadView(catalog.Select(""),catalog.Account);
                        compact=i%3==0;
                        expanded=i%3==1;
                        reveal=i%2==0?1:0;
                        LayoutPanel();
                        DrawToBitmap(image,ClientRectangle);
                        if (i%50==0) Application.DoEvents();
                        if (i%500==0) File.AppendAllText(file,i+" "+Resources()+Environment.NewLine);
                    }
                }
            }
            File.WriteAllText(Path.Combine(Folder,"check.txt"),stats+" "+Resources());
        }
        [STAThread]
        static int Main(string[] args) {
            try {
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (args.Length==1 && (args[0]=="--check"||args[0]=="--stress")) {
                    using (var pulse=new Pulse()) pulse.Test(args[0]=="--stress");
                    return 0;
                }
                bool created;
                using(var mutex=new Mutex(true,@"Local\CodexPulse-"+Environment.UserName,out created)) {
                    if(!created) return 0;
                    Application.Run(new Pulse());
                }
                return 0;
            } catch(Exception ex) {
                File.WriteAllText(Path.Combine(Folder,"startup.log"),ex.ToString());
                return 1;
            }
        }
    }
}
