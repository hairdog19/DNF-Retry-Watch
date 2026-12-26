// Windows Forms, .NET Framework 4.8. UI only. The OBS script remains independent.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed class WatchPanel : Form
{
    private static readonly Color Night = Hex(0x0C1422);
    private static readonly Color Surface = Hex(0x152439);
    private static readonly Color Stroke = Hex(0x2B4058);
    private static readonly Color White = Hex(0xF2F6FF);
    private static readonly Color Muted = Hex(0xB3C4DC);
    private static readonly Color Blue = Hex(0x7FB7FF);
    private static readonly Color Mint = Hex(0x69E4C0);
    private static readonly Color Gold = Hex(0xFFD082);
    private static readonly Color Red = Hex(0xFF9B95);

    private readonly float scale;
    private readonly Panel page;
    private readonly Face face;
    private readonly Label help;
    private readonly Panel helpArea;
    private readonly Label helpTitle;
    private readonly Timer clock;
    private bool busy, polling;
    private int generation;
    private DateTime noteUntil = DateTime.MinValue;
    private string lastStatus = "";
    private static Color Hex(int x) { return Color.FromArgb(unchecked((int)0xFF000000) | x); }
    private int P(float value) { return (int)Math.Round(value * scale); }
    private static Font Ui(float size, bool bold)
    {
        return new Font("맑은 고딕", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public WatchPanel()
    {
        AutoScaleMode = AutoScaleMode.None;
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            scale = Math.Max(1f, g.DpiX / 96f);
        Text = "던파 재도전 알리미";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Night;
        ForeColor = White;
        Font = Ui(P(14), false);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScroll = true;
        DoubleBuffered = true;
        page = Page(this, 616, 544);
        page.Paint += delegate(object s, PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Brush b = new SolidBrush(Blue))
            using (Pen p = new Pen(Blue, 2.5f))
            {
                g.FillEllipse(b, 24, 34, 6, 6);
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawArc(p, 17, 27, 20, 20, -55, 110);
                g.DrawArc(p, 10, 20, 34, 34, -55, 110);
            }
            using (Pen p = new Pen(Stroke)) g.DrawLine(p, 24, 457, 592, 457);
        };
        LabelAt(page, "던파 재도전 알리미", 56, 16, 382, 40, 22, White, true);
        ActionKey(page, "알림 설정", 468, 17, 124, 39, "settings", false, OpenOptions);

        face = new Face(scale);
        Put(page, face, 24, 72, 568, 218);

        ActionKey(page, "감지 시작", 24, 305, 184, 47, "start", true, delegate {
            Execute("감지를 시작하고 있습니다.", delegate { Engine.Enable(true); }, "감지를 켰습니다.");
        });
        ActionKey(page, "감지 중지", 216, 305, 184, 47, "stop", false, delegate {
            Execute("감지를 중지하고 있습니다.", delegate { Engine.Enable(false); }, "감지를 껐습니다.");
        });
        ActionKey(page, "알림음 테스트", 408, 305, 184, 47, "sound", false, delegate {
            Execute("알림음을 재생하고 있습니다.", delegate { Engine.Test(); }, "알림음 재생을 요청했습니다.");
        });

        helpTitle = LabelAt(page, "안내", 26, 367, 560, 22, 13, Blue, true);
        helpArea = new Panel { AutoScroll = true, BackColor = Night };
        Put(page, helpArea, 26, 395, 564, 52);
        help = LabelAt(helpArea, "", 0, 0, 535, 46, 14, Muted, false);
        help.TextAlign = ContentAlignment.TopLeft;
        help.AutoEllipsis = false;
        help.MaximumSize = new Size(helpArea.Width - SystemInformation.VerticalScrollBarWidth - P(6), 0);
        help.AutoSize = true;

        LabelAt(page, "OBS 연동", 24, 470, 208, 26, 16, White, true);
        LabelAt(page, "비밀상점 · 재도전 비활성", 24, 496, 225, 23, 13, Muted, false);
        ActionKey(page, "자동 설치 및 설정", 264, 474, 186, 43, "setup", false, Setup);
        ActionKey(page, "백업 복구", 458, 474, 134, 43, "restore", false, RestoreBackup);
        clock = new Timer { Interval = 800 };
        clock.Tick += delegate { RefreshStatus(); };
        Shown += delegate { ReadOptions(); RefreshStatus(); clock.Start(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (busy && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                Note("작업 중", "작업이 끝나면 창을 닫을 수 있습니다.", Gold);
            }
        };
    }

    public void StartWatching(){
        Execute("OBS와 연결 중입니다.", delegate { Engine.Enable(true); }, "감지 시작을 요청했습니다.");
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && clock != null) clock.Dispose();
        base.Dispose(disposing);
    }

    // The built-in DPI autoscaler cannot reliably handle partial clipping on older
    // frameworks. Scale all control bounds once and scroll on small work areas.
    private Panel Page(Form owner, int width, int height)
    {
        Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
        int w = P(width), h = P(height);
        int availableW = Math.Max(P(280), work.Width - P(34));
        int availableH = Math.Max(P(250), work.Height - P(62));
        owner.AutoScroll = true;
        owner.ClientSize = new Size(Math.Min(availableW, w + (availableH < h ? SystemInformation.VerticalScrollBarWidth : 0)), Math.Min(availableH, h));
        Panel panel = new Panel { BackColor = Night, Size = new Size(w, h) };
        owner.Controls.Add(panel);
        return panel;
    }
    private void Put(Control parent, Control child, int x, int y, int width, int height)
    {
        child.Bounds = new Rectangle(P(x), P(y), P(width), P(height));
        parent.Controls.Add(child);
    }
    private Label LabelAt(Control parent, string text, int x, int y, int width, int height, int size, Color color, bool bold)
    {
        Label label = new Label { ForeColor = color, Font = Ui(P(size), bold), Text = text,
            UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        Put(parent, label, x, y, width, height);
        return label;
    }
    private KeyButton ActionKey(Control parent, string text, int x, int y, int width, int height, string symbol, bool primary, EventHandler onClick)
    {
        KeyButton button = new KeyButton(text, symbol, primary, scale);
        Put(parent, button, x, y, width, height);
        if (onClick != null) button.Click += onClick;
        return button;
    }

    private void Note(string title, string text, Color color)
    {
        helpTitle.Text = title;
        helpTitle.ForeColor = color;
        if (help.Text != text) {
            helpArea.AutoScrollPosition = Point.Empty;
            help.Text = text;
        }
    }
    private void ReadOptions()
    {
        try { face.SetValues(Engine.ReadOptions()); }
        catch (Exception ex) {
            Note("설정을 불러올 수 없습니다", ex.Message, Red);
            noteUntil = DateTime.UtcNow.AddSeconds(7);
        }
    }
    private async void RefreshStatus()
    {
        if (busy || polling || IsDisposed) return;
        polling = true;
        int ticket = generation;
        try {
            string[] state = await Task.Run<string[]>(delegate { return Engine.Status(); });
            if (IsDisposed || busy || generation != ticket) return;
            if (state == null || state.Length < 4) throw new InvalidOperationException("알리미에서 상태를 받지 못했습니다.");
            string badge = state[2] ?? "";
            face.SetState(state[0], state[1], badge);
            if (DateTime.UtcNow >= noteUntil || (lastStatus != badge && badge == "알림 중")) {
                string hint = String.IsNullOrWhiteSpace(state[3])
                    ? "중앙 비밀상점 안내와 회색 재도전(F10)을 확인합니다."
                    : state[3];
                Note("안내", hint, Blue);
            }
            lastStatus = badge;
        }
        catch (Exception ex) {
            if (IsDisposed || busy || generation != ticket) return;
            face.SetState("확인 필요", "OBS 연결 상태를 확인하세요.", "상태 확인 실패");
            Note("연결 오류", ex.Message, Red);
        }
        finally { polling = false; }
    }
    private async void Execute(string start, Action<Action<string>> task, string success)
    {
        if (busy) return;
        busy = true;
        int ticket = ++generation;
        foreach (Control c in page.Controls) if (c is Button) c.Enabled = false;
        Note("작업 중", start, Gold);
        try {
            IProgress<string> reporter = new Progress<string>(delegate(string text) {
                if (!IsDisposed && busy && ticket == generation && !String.IsNullOrWhiteSpace(text)) Note("작업 중", text, Gold);
            });
            await Task.Run(delegate { task(reporter.Report); });
            if (IsDisposed) return;
            Note("완료", success, Mint);
            noteUntil = DateTime.UtcNow.AddSeconds(3);
            ReadOptions();
        }
        catch (Exception ex) {
            if (IsDisposed) return;
            Note("확인 필요", ex.Message, Red);
            noteUntil = DateTime.UtcNow.AddSeconds(12);
            MessageBox.Show(this, ex.Message, "던파 재도전 알리미", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally {
            busy = false;
            if (!IsDisposed) {
                foreach (Control c in page.Controls) if (c is Button) c.Enabled = true;
                RefreshStatus();
            }
        }
    }
    private void Setup(object sender, EventArgs e)
    {
        if (MessageBox.Show(this, "기존 설치 상태를 점검하고 누락된 구성 요소를 설치합니다.\n설정 변경 전에는 OBS 설정을 백업합니다.\n\nOBS가 열려 있다면 방송과 녹화를 마치고 OBS를 종료한 뒤 진행하세요.\n자동 설정을 시작할까요?",
            "자동 설치 및 설정", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            Execute("OBS 설치 상태를 확인하고 있습니다.", Engine.Setup, "설정이 완료되었습니다. 감지 상태를 확인하세요.");
    }
    private void RestoreBackup(object sender, EventArgs e)
    {
        if (MessageBox.Show(this, "백업된 OBS 설정으로 되돌리면 백업 후 변경한 내용이 사라질 수 있습니다.\n방송과 녹화를 마치고 OBS를 종료한 뒤 진행하세요.\n\n백업을 복구할까요?",
            "백업 복구", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            Execute("백업을 복구하고 있습니다.", Engine.Restore, "복구가 완료되었습니다.");
    }
    private void OpenOptions(object sender, EventArgs e)
    {
        int[] values;
        try {
            values = Engine.ReadOptions();
            if (values == null || values.Length < 3) throw new InvalidOperationException("설정값을 확인할 수 없습니다.");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "알림 설정", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        using (Form dlg = new Form()) {
            dlg.Text = "알림 설정";
            dlg.AutoScaleMode = AutoScaleMode.None;
            dlg.Font = Font;
            dlg.ShowIcon = false;
            dlg.ShowInTaskbar = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.BackColor = Night;
            dlg.ForeColor = White;
            dlg.MinimizeBox = dlg.MaximizeBox = false;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            Panel content = Page(dlg, 492, 366);
            LabelAt(content, "알림 설정", 22, 12, 422, 37, 21, White, true);
            LabelAt(content, "비밀상점 안내는 즉시 울립니다. 반복 간격과 음량은 공통입니다.", 22, 49, 460, 23, 14, Muted, false);
            string[] names = { "비활성 유지 시간", "반복 간격", "알림 음량" };
            string[] hints = { "재도전이 회색으로 바뀐 뒤 알림까지 대기", "비활성 상태가 이어질 때 다음 알림까지 대기", "Windows 전체 음량은 그대로 유지" };
            NumericUpDown[] box = new NumericUpDown[3];
            for (int i = 0; i < 3; ++i) {
                int y = 90 + i * 65;
                LabelAt(content, names[i], 22, y, 288, 23, 15, White, true);
                LabelAt(content, hints[i], 22, y + 25, 298, 21, 13, Muted, false);
                box[i] = new NumericUpDown { Minimum = i == 2 ? -30 : 1, Maximum = i == 2 ? 0 : 60,
                    Font = Ui(P(18), true), AccessibleName = names[i], BackColor = Surface, ForeColor = White,
                    BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center };
                box[i].Value = Math.Max(box[i].Minimum, Math.Min(box[i].Maximum, values[i]));
                Put(content, box[i], 330, y + 8, 97, 35);
                LabelAt(content, i == 2 ? "dB" : "초", 438, y + 7, 42, 29, 15, Muted, false);
            }
            ActionKey(content, "기본값", 22, 302, 113, 42, "", false, delegate {
                box[0].Value = 5; box[1].Value = 1; box[2].Value = 0;
            });
            KeyButton cancel = ActionKey(content, "취소", 238, 302, 108, 42, "", false, null);
            KeyButton save = ActionKey(content, "저장", 358, 302, 111, 42, "", true, null);
            cancel.DialogResult = DialogResult.Cancel;
            save.DialogResult = DialogResult.OK;
            dlg.AcceptButton = save;
            dlg.CancelButton = cancel;
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            int delay = (int)box[0].Value, repeat = (int)box[1].Value, volume = (int)box[2].Value;
            Execute("알림 설정을 저장하고 있습니다.", delegate { Engine.Options(delay, repeat, volume); }, "알림 설정을 저장했습니다.");
        }
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float radius)
    {
        GraphicsPath path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class Face : Control
    {
        private readonly float k;
        private string value = "상태 확인 중", detail = "OBS", badge = "연결 확인";
        private string[] settings = { "—", "—", "—" };
        private static readonly string[] Labels = { "비활성 유지 시간", "반복 간격", "알림 음량" };
        public Face(float factor)
        {
            k = factor;
            DoubleBuffered = true;
            BackColor = Night;
            AccessibleRole = AccessibleRole.StaticText;
        }
        internal void SetValues(int[] v)
        {
            if (v == null || v.Length < 3) return;
            settings = new string[] { v[0] + "초", v[1] + "초", v[2] + " dB" };
            Invalidate();
        }
        internal void SetState(string title, string body, string status)
        {
            if (value == title && detail == body && badge == status) return;
            value = title ?? ""; detail = body ?? ""; badge = status ?? "";
            AccessibleName = badge + " " + value + " " + detail;
            Invalidate();
        }
        private void Letter(Graphics g, string text, float x, float y, float w, float h, int size, Color color, bool bold)
        {
            Rectangle area = Rectangle.Round(new RectangleF(x*k,y*k,w*k,h*k));
            using (Font f = Ui(k * size, bold))
                TextRenderer.DrawText(g, text, f, area, color, TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color accent = badge == "정상" ? Mint : badge == "알림 중" ? Gold :
                badge.Contains("실패") || badge.Contains("오류") ? Red :
                badge.Contains("설치") || badge.Contains("대기") ? Blue : Muted;
            GraphicsState original = g.Save();
            g.ScaleTransform(k, k);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath outer = Rounded(1,1,566,216,15))
            using (Brush bg = new LinearGradientBrush(new Point(0,0),new Point(555,140),Surface,Hex(0x1B3050)))
            using (Pen p = new Pen(Stroke))
            using (Brush dot = new SolidBrush(accent)) {
                g.FillPath(bg, outer);
                g.DrawPath(p,outer);
                g.FillEllipse(dot,24,26,8,8);
                g.DrawLine(p,23,137,545,137);
                g.DrawLine(p,195,154,195,201);
                g.DrawLine(p,381,154,381,201);
            }
            using (Brush halo = new SolidBrush(Color.FromArgb(18,accent)))
            using (Pen line = new Pen(Color.FromArgb(66,accent),1.1f))
            using (Pen icon = new Pen(accent,2.7f)) {
                g.FillEllipse(halo,452,26,86,86);
                g.DrawEllipse(line,452,26,86,86);
                g.FillEllipse(halo,462,36,66,66);
                icon.StartCap = icon.EndCap = LineCap.Round; icon.LineJoin = LineJoin.Round;
                g.DrawArc(icon,482,51,26,27,180,180);
                g.DrawLines(icon,new Point[]{new Point(482,65),new Point(482,71),new Point(478,78),new Point(512,78),new Point(508,71),new Point(508,65)});
                g.DrawArc(icon,490,78,10,10,25,130);
                g.DrawLine(icon,495,48,495,51);
                if (badge == "알림 중") {
                    g.DrawArc(icon,474,45,42,42,193,35);
                    g.DrawArc(icon,474,45,42,42,312,35);
                }
            }
            g.Restore(original);
            Letter(g,badge,40,15,394,29,14,accent,true);
            Letter(g,value,22,45,416,44,value.Length > 15 ? 21 : 27,White,true);
            Letter(g,detail,24,93,415,26,14,Muted,false);
            int[] left = { 24,219,405 };
            for (int i = 0; i < 3; i++) {
                Letter(g,Labels[i],left[i],149,143,23,13,Muted,false);
                Letter(g,settings[i],left[i],171,143,32,20,White,true);
            }
        }
    }

    private sealed class KeyButton : Button
    {
        private readonly string symbol;
        private readonly bool primary;
        private readonly float k;
        private bool over, down;
        public KeyButton(string text, string glyph, bool main, float factor)
        {
            Text = text;
            AccessibleName = text;
            symbol = glyph;
            primary = main;
            k = factor;
            Font = Ui(14*k,true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Night;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { over=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over=down=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down=true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down=false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Color fill = !Enabled ? Surface : primary ? (down ? Hex(0x4988D7) : over ? Hex(0xA6D2FF) : Blue)
                : down ? Stroke : over ? Hex(0x263F60) : Hex(0x192B42);
            Color ink = !Enabled ? Hex(0x91A2B7) : primary ? Night : White;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Brush bg = new SolidBrush(fill))
            using (Pen outline = new Pen(Focused && ShowFocusCues ? White : primary ? fill : Stroke,k))
            using (GraphicsPath shape = Rounded(k,k,Width-2*k,Height-2*k,9*k)) {
                g.FillPath(bg,shape);
                g.DrawPath(outline,shape);
            }
            int gap = symbol.Length > 0 ? (int)(26*k) : 0;
            int textW = TextRenderer.MeasureText(g,Text,Font,Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            int left = Math.Max((int)(6*k),(Width-textW-gap)/2);
            if (gap > 0) {
                GraphicsState old = g.Save();
                g.TranslateTransform(left,Height/2f - 9*k);
                g.ScaleTransform(k,k);
                using (Pen p = new Pen(ink,1.7f))
                using (Brush b = new SolidBrush(ink)) {
                    p.StartCap = p.EndCap = LineCap.Round;
                    if (symbol == "start") g.FillPolygon(b,new Point[]{new Point(4,2),new Point(15,9),new Point(4,16)});
                    if (symbol == "stop") g.FillRectangle(b,3,3,12,12);
                    if (symbol == "sound") {
                        g.FillPolygon(b,new Point[]{new Point(1,6),new Point(5,6),new Point(9,2),new Point(9,16),new Point(5,12),new Point(1,12)});
                        g.DrawArc(p,6,5,8,8,-53,106); g.DrawArc(p,2,2,15,14,-49,98);
                    }
                    if (symbol == "settings") {
                        g.DrawLine(p,1,5,16,5); g.DrawLine(p,1,13,16,13);
                        g.FillEllipse(b,3,2,6,6); g.FillEllipse(b,9,10,6,6);
                    }
                    if (symbol == "setup") {
                        g.DrawLine(p,9,1,9,11); g.DrawLines(p,new Point[]{new Point(5,7),new Point(9,11),new Point(13,7)});
                        g.DrawLines(p,new Point[]{new Point(2,12),new Point(2,16),new Point(16,16),new Point(16,12)});
                    }
                    if (symbol == "restore") {
                        g.DrawArc(p,2,2,14,14,214,298);
                        g.DrawLines(p,new Point[]{new Point(2,1),new Point(2,6),new Point(7,6)});
                    }
                }
                g.Restore(old);
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle(left+gap,0,Width-left-gap,Height),ink,
                TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}
