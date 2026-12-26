using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Chistovik
{
    internal static class AppInfo
    {
        public const string ProductName = "Чистовик";
        public const string Version = "2.0.0";
        public const string Author = "Depechehu";
        public const string EulaVersion = "2.0";
        public const string RepoUrl = "https://github.com/Depechehu/chistovik";
        public const string RegistryPath = @"Software\Depechehu\Chistovik";
    }

    internal static class Resources
    {
        public static string ReadText(string name)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("Chistovik." + name))
            {
                if (s == null) return string.Empty;
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    return r.ReadToEnd();
                }
            }
        }

        public static string License { get { return ReadText("LICENSE"); } }
        public static string Eula { get { return ReadText("EULA.txt"); } }
        public static string ThirdParty { get { return ReadText("THIRD_PARTY_NOTICES.txt"); } }
    }

    internal static class LicenseStore
    {
        public static bool IsAccepted()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppInfo.RegistryPath, false))
                {
                    if (k == null) return false;
                    object v = k.GetValue("EulaVersion");
                    return v != null && string.Equals(v.ToString(), AppInfo.EulaVersion, StringComparison.Ordinal);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void SaveAccepted()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppInfo.RegistryPath))
                {
                    if (k != null)
                    {
                        k.SetValue("EulaVersion", AppInfo.EulaVersion);
                        k.SetValue("EulaAcceptedAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    }
                }
            }
            catch (Exception) { }
        }

        public static bool EnsureAccepted()
        {
            if (IsAccepted()) return true;
            using (EulaDialog dlg = new EulaDialog())
            {
                if (dlg.ShowDialog() != DialogResult.OK) return false;
            }
            SaveAccepted();
            return true;
        }
    }

    internal static class Ui
    {
        public static readonly Color Bg = Color.FromArgb(242, 247, 246);
        public static readonly Color Card = Color.White;
        public static readonly Color TextMain = Color.FromArgb(20, 33, 31);
        public static readonly Color TextMuted = Color.FromArgb(96, 121, 117);
        public static readonly Color Accent = Color.FromArgb(13, 148, 136);
        public static readonly Color AccentHover = Color.FromArgb(15, 118, 110);
        public static readonly Color AccentSoft = Color.FromArgb(236, 253, 245);
        public static readonly Color Border = Color.FromArgb(217, 229, 226);
        public static readonly Color Good = Color.FromArgb(5, 150, 105);
        public static readonly Color Warn = Color.FromArgb(180, 83, 9);
        public static readonly Color Bad = Color.FromArgb(190, 18, 60);
        public static readonly Font Base = new Font("Segoe UI", 9.5f);
        public static readonly Font Small = new Font("Segoe UI", 8.5f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 16f, FontStyle.Bold);
        public static readonly Font Section = new Font("Segoe UI Semibold", 10f, FontStyle.Bold);
        public static readonly Font ButtonFont = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
        public static readonly Font BigButton = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold);

        public static Button MakeButton(string text, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Border;
            b.BackColor = primary ? Accent : Card;
            b.ForeColor = primary ? Color.White : TextMain;
            b.Font = primary ? ButtonFont : Base;
            b.Height = 36;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.MouseOverBackColor = primary ? AccentHover : AccentSoft;
            b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(17, 94, 89) : Color.FromArgb(209, 250, 229);
            return b;
        }
    }

    internal sealed class CardPanel : Panel
    {
        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Padding = new Padding(16);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = RoundRect(r, 14))
            using (SolidBrush bg = new SolidBrush(Ui.Card))
            using (Pen pen = new Pen(Ui.Border, 1f))
            {
                e.Graphics.FillPath(bg, path);
                e.Graphics.DrawPath(pen, path);
            }
        }

        public static GraphicsPath RoundRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class MainForm : Form
    {
        private sealed class DupEntry
        {
            public string Path;
            public long Size;
        }

        private readonly List<CleanCategory> categories;
        private readonly Dictionary<string, CleanScanResult> scans = new Dictionary<string, CleanScanResult>();
        private volatile bool busy;
        private volatile bool cleaning;
        private TabControl tabs;
        private ListView listView;
        private Label lblSummary;
        private Label lblStatus;
        private ProgressBar progress;
        private Button btnRescan;
        private Button btnClean;
        private Button btnAll;
        private Button btnNone;
        private Button btnAbout;
        private TextBox txtDupFolder;
        private Button btnDupBrowse;
        private Button btnDupFind;
        private Button btnDupDelete;
        private ListView listDup;
        private Label lblDupInfo;
        private TextBox txtLargeFolder;
        private Button btnLargeBrowse;
        private Button btnLargeFind;
        private ListView listLarge;
        private Label lblLargeInfo;
        private Button btnLargeOpen;
        private bool suppressDup;
        private string dupSummaryBase = "Дубликаты ещё не искались";

        public MainForm()
        {
            categories = Core.BuildDefaultCategories();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = AppInfo.ProductName + " " + AppInfo.Version;
            Font = Ui.Base;
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            ClientSize = new Size(980, 720);
            MinimumSize = new Size(920, 640);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            BuildHeader();
            BuildMain();
            BuildBottom();

            Shown += delegate { StartScan(); };
            FormClosing += OnFormClosing;
        }

        private void BuildHeader()
        {
            CardPanel header = new CardPanel();
            header.Location = new Point(12, 12);
            header.Size = new Size(956, 78);
            header.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            PictureBox logo = new PictureBox();
            logo.Location = new Point(16, 16);
            logo.Size = new Size(44, 44);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.BackColor = Color.White;
            try
            {
                Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) logo.Image = ic.ToBitmap();
            }
            catch (Exception) { }

            Label title = new Label();
            title.Text = AppInfo.ProductName;
            title.Font = Ui.Title;
            title.AutoSize = true;
            title.BackColor = Color.White;
            title.ForeColor = Ui.TextMain;
            title.Location = new Point(72, 12);

            Label subtitle = new Label();
            subtitle.Text = "Чистка, дубликаты и большие файлы. Офлайн, без рекламы и телеметрии.";
            subtitle.Font = Ui.Base;
            subtitle.AutoSize = true;
            subtitle.BackColor = Color.White;
            subtitle.ForeColor = Ui.TextMuted;
            subtitle.Location = new Point(74, 44);

            btnAbout = Ui.MakeButton("О программе", false);
            btnAbout.Size = new Size(132, 34);
            btnAbout.Location = new Point(header.Width - 132 - 16, 22);
            btnAbout.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnAbout.Click += delegate { ShowAbout(); };

            header.Controls.Add(logo);
            header.Controls.Add(title);
            header.Controls.Add(subtitle);
            header.Controls.Add(btnAbout);
            Controls.Add(header);
        }

        private void BuildMain()
        {
            CardPanel card = new CardPanel();
            card.Location = new Point(12, 100);
            card.Size = new Size(956, 504);
            card.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            card.Padding = new Padding(10, 8, 10, 10);

            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Font = Ui.Base;

            TabPage tabClean = new TabPage("Очистка");
            TabPage tabDup = new TabPage("Дубликаты");
            TabPage tabLarge = new TabPage("Большие файлы");
            tabClean.BackColor = Color.White;
            tabDup.BackColor = Color.White;
            tabLarge.BackColor = Color.White;

            BuildCleanTab(tabClean);
            BuildDupTab(tabDup);
            BuildLargeTab(tabLarge);

            tabs.TabPages.Add(tabClean);
            tabs.TabPages.Add(tabDup);
            tabs.TabPages.Add(tabLarge);
            card.Controls.Add(tabs);
            Controls.Add(card);
        }

        private void BuildCleanTab(TabPage page)
        {
            Panel toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 38;
            toolbar.BackColor = Color.White;

            Label head = new Label();
            head.Text = "Что можно почистить";
            head.Font = Ui.Section;
            head.AutoSize = true;
            head.BackColor = Color.White;
            head.ForeColor = Ui.TextMain;
            head.Location = new Point(0, 8);

            btnAll = Ui.MakeButton("Отметить всё", false);
            btnAll.Size = new Size(108, 28);
            btnAll.Font = Ui.Small;
            btnAll.Location = new Point(700, 2);
            btnAll.Click += delegate { SetAllChecked(true); };

            btnNone = Ui.MakeButton("Снять всё", false);
            btnNone.Size = new Size(108, 28);
            btnNone.Font = Ui.Small;
            btnNone.Location = new Point(816, 2);
            btnNone.Click += delegate { SetAllChecked(false); };

            toolbar.Controls.Add(head);
            toolbar.Controls.Add(btnAll);
            toolbar.Controls.Add(btnNone);
            toolbar.Resize += delegate
            {
                btnNone.Left = toolbar.ClientSize.Width - btnNone.Width - 4;
                btnAll.Left = btnNone.Left - btnAll.Width - 8;
            };

            listView = new ListView();
            listView.Dock = DockStyle.Fill;
            listView.View = View.Details;
            listView.CheckBoxes = true;
            listView.FullRowSelect = true;
            listView.HideSelection = false;
            listView.BorderStyle = BorderStyle.None;
            listView.BackColor = Color.White;
            listView.ForeColor = Ui.TextMain;
            listView.Font = Ui.Base;
            listView.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            listView.ShowItemToolTips = true;
            listView.Columns.Add("Раздел", 236);
            listView.Columns.Add("Что удаляется", 452);
            listView.Columns.Add("Занято", 120);
            listView.ItemChecked += delegate { UpdateSummary(); };

            for (int i = 0; i < categories.Count; i++)
            {
                CleanCategory c = categories[i];
                ListViewItem item = new ListViewItem(c.Title);
                item.Name = c.Id;
                item.Tag = c;
                item.Checked = c.DefaultChecked;
                item.SubItems.Add(c.Description);
                item.SubItems.Add("…");
                item.ToolTipText = c.Description;
                listView.Items.Add(item);
            }

            page.Controls.Add(listView);
            page.Controls.Add(toolbar);
        }

        private void BuildDupTab(TabPage page)
        {
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 66;
            top.BackColor = Color.White;

            Label cap = new Label();
            cap.Text = "Папка для поиска дубликатов:";
            cap.Font = Ui.Small;
            cap.ForeColor = Ui.TextMuted;
            cap.AutoSize = true;
            cap.BackColor = Color.White;
            cap.Location = new Point(2, 4);

            txtDupFolder = new TextBox();
            txtDupFolder.Location = new Point(2, 28);
            txtDupFolder.Size = new Size(560, 26);
            txtDupFolder.Font = Ui.Base;
            try { txtDupFolder.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch (Exception) { }

            btnDupBrowse = Ui.MakeButton("Обзор…", false);
            btnDupBrowse.Size = new Size(84, 30);
            btnDupBrowse.Font = Ui.Small;
            btnDupBrowse.Location = new Point(568, 26);
            btnDupBrowse.Click += delegate { BrowseFolder(txtDupFolder, "Выберите папку для поиска дубликатов"); };

            btnDupFind = Ui.MakeButton("Найти дубликаты", true);
            btnDupFind.Size = new Size(150, 30);
            btnDupFind.Font = Ui.Small;
            btnDupFind.Location = new Point(660, 26);
            btnDupFind.Click += delegate { StartDupSearch(); };

            top.Controls.Add(cap);
            top.Controls.Add(txtDupFolder);
            top.Controls.Add(btnDupBrowse);
            top.Controls.Add(btnDupFind);
            top.Resize += delegate
            {
                btnDupFind.Left = top.ClientSize.Width - btnDupFind.Width - 2;
                btnDupBrowse.Left = btnDupFind.Left - btnDupBrowse.Width - 8;
                txtDupFolder.Width = Math.Max(140, btnDupBrowse.Left - 8);
            };

            listDup = new ListView();
            listDup.Dock = DockStyle.Fill;
            listDup.View = View.Details;
            listDup.CheckBoxes = true;
            listDup.FullRowSelect = true;
            listDup.HideSelection = false;
            listDup.BorderStyle = BorderStyle.None;
            listDup.BackColor = Color.White;
            listDup.ForeColor = Ui.TextMain;
            listDup.Font = Ui.Base;
            listDup.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            listDup.ShowItemToolTips = true;
            listDup.Columns.Add("Файл", 220);
            listDup.Columns.Add("Папка", 400);
            listDup.Columns.Add("Размер", 90);
            listDup.ItemChecked += delegate { if (!suppressDup) UpdateDupInfo(); };
            listDup.DoubleClick += delegate
            {
                if (listDup.SelectedItems.Count > 0)
                {
                    DupEntry de = listDup.SelectedItems[0].Tag as DupEntry;
                    if (de != null) OpenInExplorer(de.Path);
                }
            };

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 46;
            bottom.BackColor = Color.White;

            lblDupInfo = new Label();
            lblDupInfo.Text = dupSummaryBase;
            lblDupInfo.AutoSize = false;
            lblDupInfo.AutoEllipsis = true;
            lblDupInfo.Location = new Point(2, 14);
            lblDupInfo.Size = new Size(680, 22);
            lblDupInfo.ForeColor = Ui.TextMuted;
            lblDupInfo.Font = Ui.Base;
            lblDupInfo.BackColor = Color.White;

            btnDupDelete = Ui.MakeButton("Удалить отмеченные", true);
            btnDupDelete.Size = new Size(190, 34);
            btnDupDelete.Font = Ui.Small;
            btnDupDelete.Enabled = false;
            btnDupDelete.Location = new Point(720, 6);
            btnDupDelete.Click += delegate { DeleteSelectedDuplicates(); };
            bottom.Resize += delegate
            {
                btnDupDelete.Left = bottom.ClientSize.Width - btnDupDelete.Width - 2;
                lblDupInfo.Width = Math.Max(120, btnDupDelete.Left - 12);
            };

            bottom.Controls.Add(lblDupInfo);
            bottom.Controls.Add(btnDupDelete);

            page.Controls.Add(listDup);
            page.Controls.Add(bottom);
            page.Controls.Add(top);
        }

        private void BuildLargeTab(TabPage page)
        {
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 66;
            top.BackColor = Color.White;

            Label cap = new Label();
            cap.Text = "Где искать большие файлы:";
            cap.Font = Ui.Small;
            cap.ForeColor = Ui.TextMuted;
            cap.AutoSize = true;
            cap.BackColor = Color.White;
            cap.Location = new Point(2, 4);

            txtLargeFolder = new TextBox();
            txtLargeFolder.Location = new Point(2, 28);
            txtLargeFolder.Size = new Size(560, 26);
            txtLargeFolder.Font = Ui.Base;
            try { txtLargeFolder.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch (Exception) { }

            btnLargeBrowse = Ui.MakeButton("Обзор…", false);
            btnLargeBrowse.Size = new Size(84, 30);
            btnLargeBrowse.Font = Ui.Small;
            btnLargeBrowse.Location = new Point(568, 26);
            btnLargeBrowse.Click += delegate { BrowseFolder(txtLargeFolder, "Выберите папку для поиска больших файлов"); };

            btnLargeFind = Ui.MakeButton("Найти большие файлы", true);
            btnLargeFind.Size = new Size(170, 30);
            btnLargeFind.Font = Ui.Small;
            btnLargeFind.Location = new Point(660, 26);
            btnLargeFind.Click += delegate { StartLargeSearch(); };

            top.Controls.Add(cap);
            top.Controls.Add(txtLargeFolder);
            top.Controls.Add(btnLargeBrowse);
            top.Controls.Add(btnLargeFind);
            top.Resize += delegate
            {
                btnLargeFind.Left = top.ClientSize.Width - btnLargeFind.Width - 2;
                btnLargeBrowse.Left = btnLargeFind.Left - btnLargeBrowse.Width - 8;
                txtLargeFolder.Width = Math.Max(140, btnLargeBrowse.Left - 8);
            };

            listLarge = new ListView();
            listLarge.Dock = DockStyle.Fill;
            listLarge.View = View.Details;
            listLarge.FullRowSelect = true;
            listLarge.HideSelection = false;
            listLarge.BorderStyle = BorderStyle.None;
            listLarge.BackColor = Color.White;
            listLarge.ForeColor = Ui.TextMain;
            listLarge.Font = Ui.Base;
            listLarge.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            listLarge.ShowItemToolTips = true;
            listLarge.Columns.Add("Файл", 240);
            listLarge.Columns.Add("Папка", 400);
            listLarge.Columns.Add("Размер", 90);
            listLarge.Columns.Add("Изменён", 110);
            listLarge.SelectedIndexChanged += delegate { if (btnLargeOpen != null) btnLargeOpen.Enabled = !busy && listLarge.SelectedItems.Count > 0; };
            listLarge.DoubleClick += delegate
            {
                if (listLarge.SelectedItems.Count > 0) OpenInExplorer(listLarge.SelectedItems[0].Tag as string);
            };

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 46;
            bottom.BackColor = Color.White;

            lblLargeInfo = new Label();
            lblLargeInfo.Text = "Большие файлы ещё не искались";
            lblLargeInfo.AutoSize = false;
            lblLargeInfo.AutoEllipsis = true;
            lblLargeInfo.Location = new Point(2, 14);
            lblLargeInfo.Size = new Size(680, 22);
            lblLargeInfo.ForeColor = Ui.TextMuted;
            lblLargeInfo.Font = Ui.Base;
            lblLargeInfo.BackColor = Color.White;

            btnLargeOpen = Ui.MakeButton("Открыть расположение", false);
            btnLargeOpen.Size = new Size(170, 34);
            btnLargeOpen.Font = Ui.Small;
            btnLargeOpen.Enabled = false;
            btnLargeOpen.Location = new Point(740, 6);
            btnLargeOpen.Click += delegate
            {
                if (listLarge.SelectedItems.Count > 0) OpenInExplorer(listLarge.SelectedItems[0].Tag as string);
            };
            bottom.Resize += delegate
            {
                btnLargeOpen.Left = bottom.ClientSize.Width - btnLargeOpen.Width - 2;
                lblLargeInfo.Width = Math.Max(120, btnLargeOpen.Left - 12);
            };

            bottom.Controls.Add(lblLargeInfo);
            bottom.Controls.Add(btnLargeOpen);

            page.Controls.Add(listLarge);
            page.Controls.Add(bottom);
            page.Controls.Add(top);
        }

        private void BuildBottom()
        {
            lblSummary = new Label();
            lblSummary.Text = "Выбрано: 0 Б";
            lblSummary.AutoSize = false;
            lblSummary.Location = new Point(14, 616);
            lblSummary.Size = new Size(900, 22);
            lblSummary.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lblSummary.Font = Ui.Section;
            lblSummary.ForeColor = Ui.TextMain;

            lblStatus = new Label();
            lblStatus.Text = "Подготовка…";
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(14, 640);
            lblStatus.Size = new Size(936, 22);
            lblStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lblStatus.ForeColor = Ui.TextMuted;
            lblStatus.Font = Ui.Base;

            progress = new ProgressBar();
            progress.Location = new Point(14, 676);
            progress.Size = new Size(610, 18);
            progress.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            progress.Style = ProgressBarStyle.Continuous;

            btnRescan = Ui.MakeButton("Анализировать заново", false);
            btnRescan.Location = new Point(640, 664);
            btnRescan.Size = new Size(150, 40);
            btnRescan.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnRescan.Click += delegate { StartScan(); };

            btnClean = Ui.MakeButton("Очистить выбранное", true);
            btnClean.Font = Ui.BigButton;
            btnClean.Location = new Point(800, 660);
            btnClean.Size = new Size(166, 46);
            btnClean.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnClean.Click += delegate { StartClean(); };

            Controls.Add(lblSummary);
            Controls.Add(lblStatus);
            Controls.Add(progress);
            Controls.Add(btnRescan);
            Controls.Add(btnClean);
        }

        private void BrowseFolder(TextBox target, string title)
        {
            if (busy) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = title;
                dlg.ShowNewFolderButton = false;
                string current = target.Text;
                if (!string.IsNullOrEmpty(current) && Directory.Exists(current)) dlg.SelectedPath = current;
                if (dlg.ShowDialog(this) == DialogResult.OK) target.Text = dlg.SelectedPath;
            }
        }

        private void OpenInExplorer(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception) { }
        }

        private void SetAllChecked(bool value)
        {
            if (busy) return;
            listView.BeginUpdate();
            for (int i = 0; i < listView.Items.Count; i++) listView.Items[i].Checked = value;
            listView.EndUpdate();
            UpdateSummary();
        }

        private List<CleanCategory> SelectedCategories()
        {
            List<CleanCategory> list = new List<CleanCategory>();
            for (int i = 0; i < listView.Items.Count; i++)
            {
                if (listView.Items[i].Checked)
                {
                    CleanCategory c = listView.Items[i].Tag as CleanCategory;
                    if (c != null) list.Add(c);
                }
            }
            return list;
        }

        private void UpdateSummary()
        {
            long bytes = 0;
            int fileCount = 0;
            int selected = 0;
            for (int i = 0; i < listView.Items.Count; i++)
            {
                if (!listView.Items[i].Checked) continue;
                selected++;
                CleanCategory c = listView.Items[i].Tag as CleanCategory;
                if (c == null) continue;
                CleanScanResult res;
                if (scans.TryGetValue(c.Id, out res))
                {
                    bytes += res.Bytes;
                    fileCount += res.Files;
                }
            }
            lblSummary.Text = "Выбрано разделов: " + selected + " · " + Core.FormatSize(bytes) + " · файлов: " + fileCount;
            btnClean.Enabled = !busy && selected > 0;
        }

        private void SetBusy(bool value, bool isCleaning)
        {
            busy = value;
            cleaning = isCleaning;
            btnRescan.Enabled = !value;
            btnAll.Enabled = !value;
            btnNone.Enabled = !value;
            btnAbout.Enabled = !value;
            listView.Enabled = !value;
            if (btnDupFind != null) btnDupFind.Enabled = !value;
            if (btnDupBrowse != null) btnDupBrowse.Enabled = !value;
            if (txtDupFolder != null) txtDupFolder.Enabled = !value;
            if (btnLargeFind != null) btnLargeFind.Enabled = !value;
            if (btnLargeBrowse != null) btnLargeBrowse.Enabled = !value;
            if (txtLargeFolder != null) txtLargeFolder.Enabled = !value;
            if (btnLargeOpen != null) btnLargeOpen.Enabled = !value && listLarge.SelectedItems.Count > 0;
            if (value)
            {
                btnClean.Enabled = false;
                if (btnDupDelete != null) btnDupDelete.Enabled = false;
            }
            else
            {
                progress.Style = ProgressBarStyle.Continuous;
                progress.Value = 0;
                UpdateSummary();
                UpdateDupInfo();
            }
        }

        private void StartScan()
        {
            if (busy) return;
            SetBusy(true, false);
            progress.Style = ProgressBarStyle.Marquee;
            lblStatus.ForeColor = Ui.TextMuted;
            lblStatus.Text = "Считаю размеры…";
            for (int i = 0; i < listView.Items.Count; i++)
            {
                listView.Items[i].SubItems[2].Text = "…";
                listView.Items[i].SubItems[2].ForeColor = Ui.TextMuted;
            }
            Thread worker = new Thread(ScanWorker);
            worker.IsBackground = true;
            worker.Start();
        }

        private void ScanWorker()
        {
            for (int i = 0; i < categories.Count; i++)
            {
                CleanCategory c = categories[i];
                CleanScanResult res = Core.ScanCategory(c);
                int idx = i;
                CleanCategory cat = c;
                CleanScanResult r = res;
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        scans[cat.Id] = r;
                        if (idx >= 0 && idx < listView.Items.Count)
                        {
                            ListViewItem item = listView.Items[idx];
                            if (r.Files > 0)
                            {
                                item.SubItems[2].Text = Core.FormatSize(r.Bytes);
                                item.SubItems[2].ForeColor = Ui.TextMain;
                            }
                            else if (r.Error != null)
                            {
                                item.SubItems[2].Text = "недоступно";
                                item.SubItems[2].ForeColor = Ui.Warn;
                            }
                            else
                            {
                                item.SubItems[2].Text = "0 Б";
                                item.SubItems[2].ForeColor = Ui.TextMuted;
                            }
                            StringBuilder tip = new StringBuilder();
                            tip.Append(cat.Description);
                            tip.Append("\nЗанято: ").Append(Core.FormatSize(r.Bytes)).Append(" · файлов: ").Append(r.Files);
                            if (r.Error != null) tip.Append("\nЗамечание: ").Append(r.Error);
                            item.ToolTipText = tip.ToString();
                        }
                        UpdateSummary();
                    });
                }
                catch (Exception) { }
            }
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    SetBusy(false, false);
                    long total = 0;
                    int totalFiles = 0;
                    int errors = 0;
                    for (int i = 0; i < categories.Count; i++)
                    {
                        CleanScanResult r;
                        if (scans.TryGetValue(categories[i].Id, out r))
                        {
                            total += r.Bytes;
                            totalFiles += r.Files;
                            if (r.Error != null && r.Files == 0) errors++;
                        }
                    }
                    lblStatus.ForeColor = Ui.TextMuted;
                    lblStatus.Text = "Найдено: " + Core.FormatSize(total) + " в " + totalFiles + " " + Plural(totalFiles, new string[] { "файле", "файлах", "файлах" }) + ". Отметьте разделы и нажмите «Очистить выбранное».";
                    if (errors > 0) lblStatus.Text += " Недоступных разделов: " + errors + ".";
                    UpdateSummary();
                });
            }
            catch (Exception) { }
        }

        private void StartClean()
        {
            if (busy || cleaning) return;
            List<CleanCategory> selected = SelectedCategories();
            if (selected.Count == 0) return;
            long expected = 0;
            int expectedFiles = 0;
            for (int i = 0; i < selected.Count; i++)
            {
                CleanScanResult r;
                if (scans.TryGetValue(selected[i].Id, out r)) { expected += r.Bytes; expectedFiles += r.Files; }
            }
            bool hasRecycle = false;
            for (int i = 0; i < selected.Count; i++) if (selected[i].Kind == CleanCategoryKind.RecycleBin) hasRecycle = true;

            string msg = "Будет удалено около " + Core.FormatSize(expected) + " (" + expectedFiles + " " + Plural(expectedFiles, new string[] { "файл", "файла", "файлов" }) + ").\n\n";
            if (hasRecycle) msg += "Корзина будет очищена безвозвратно — файлы из неё восстановить не получится.\n";
            msg += "Остальные разделы — временные файлы и кэш; они безопасны, но удаляются безвозвратно.\n\nПродолжить?";
            DialogResult answer = MessageBox.Show(this, msg, AppInfo.ProductName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            SetBusy(true, true);
            progress.Style = ProgressBarStyle.Continuous;
            progress.Maximum = selected.Count;
            progress.Value = 0;
            lblStatus.ForeColor = Ui.TextMuted;
            lblStatus.Text = "Чищу…";
            Thread worker = new Thread(delegate() { CleanWorker(selected); });
            worker.IsBackground = true;
            worker.Start();
        }

        private void CleanWorker(List<CleanCategory> selected)
        {
            long freed = 0;
            int deleted = 0;
            int skipped = 0;
            int problems = 0;
            for (int i = 0; i < selected.Count; i++)
            {
                CleanCategory cat = selected[i];
                CleanResult res = Core.CleanCategory(cat);
                freed += res.FreedBytes;
                deleted += res.DeletedFiles;
                skipped += res.Skipped;
                if (res.Error != null) problems++;
                CleanScanResult after = Core.ScanCategory(cat);
                int step = i + 1;
                int idx = IndexOfCategory(cat.Id);
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        scans[cat.Id] = after;
                        if (idx >= 0 && idx < listView.Items.Count)
                        {
                            ListViewItem item = listView.Items[idx];
                            if (after.Files > 0)
                            {
                                item.SubItems[2].Text = Core.FormatSize(after.Bytes);
                                item.SubItems[2].ForeColor = Ui.TextMain;
                            }
                            else if (after.Error != null)
                            {
                                item.SubItems[2].Text = "недоступно";
                                item.SubItems[2].ForeColor = Ui.Warn;
                            }
                            else
                            {
                                item.SubItems[2].Text = "0 Б";
                                item.SubItems[2].ForeColor = Ui.Good;
                            }
                            item.ToolTipText = cat.Description + "\nОсталось: " + Core.FormatSize(after.Bytes) + " · файлов: " + after.Files + (after.Error != null ? "\nЗамечание: " + after.Error : "");
                        }
                        progress.Value = Math.Min(step, progress.Maximum);
                        UpdateSummary();
                    });
                }
                catch (Exception) { }
            }
            long fFreed = freed;
            int fDeleted = deleted;
            int fSkipped = skipped;
            int fProblems = problems;
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    SetBusy(false, false);
                    string text = "Готово: освобождено " + Core.FormatSize(fFreed) + " · удалено " + fDeleted + " " + Plural(fDeleted, new string[] { "файл", "файла", "файлов" });
                    if (fSkipped > 0) text += " · пропущено занятых/недоступных: " + fSkipped;
                    if (fProblems > 0) text += " · разделов с ошибками: " + fProblems;
                    if (fFreed > 0 || fDeleted > 0)
                    {
                        string hist = Core.DefaultHistoryPath();
                        Core.AppendHistory(hist, fFreed, fDeleted);
                        long totalEver = Core.TotalFreed(hist);
                        if (totalEver > 0) text += " · всего освобождено: " + Core.FormatSize(totalEver);
                    }
                    lblStatus.ForeColor = fProblems > 0 ? Ui.Warn : Ui.Good;
                    lblStatus.Text = text;
                });
            }
            catch (Exception) { }
        }

        private void StartDupSearch()
        {
            if (busy) return;
            string folder = (txtDupFolder.Text ?? string.Empty).Trim();
            if (folder.Length == 0 || !Directory.Exists(folder))
            {
                MessageBox.Show(this, "Папка не найдена: " + folder, AppInfo.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetBusy(true, false);
            progress.Style = ProgressBarStyle.Marquee;
            lblStatus.ForeColor = Ui.TextMuted;
            lblStatus.Text = "Ищу дубликаты…";
            lblDupInfo.Text = "Сканирование папки…";
            Thread worker = new Thread(delegate() { DupWorker(folder); });
            worker.IsBackground = true;
            worker.Start();
        }

        private void DupWorker(string folder)
        {
            List<DuplicateGroup> groups = Core.FindDuplicates(folder, 1024, 30000);
            long wasted = 0;
            int extras = 0;
            int fileCount = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                DuplicateGroup g = groups[i];
                wasted += g.WastedBytes;
                extras += g.Files.Count - 1;
                fileCount += g.Files.Count;
            }
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    suppressDup = true;
                    listDup.BeginUpdate();
                    listDup.Items.Clear();
                    for (int i = 0; i < groups.Count; i++)
                    {
                        DuplicateGroup g = groups[i];
                        for (int j = 0; j < g.Files.Count; j++)
                        {
                            string path = g.Files[j];
                            DupEntry de = new DupEntry();
                            de.Path = path;
                            de.Size = g.Size;
                            ListViewItem item = new ListViewItem(Path.GetFileName(path));
                            string dir = Path.GetDirectoryName(path);
                            item.SubItems.Add(dir ?? string.Empty);
                            item.SubItems.Add(Core.FormatSize(g.Size));
                            item.Tag = de;
                            item.Checked = j > 0;
                            string shortHash = g.Hash != null && g.Hash.Length >= 12 ? g.Hash.Substring(0, 12) : (g.Hash ?? string.Empty);
                            item.ToolTipText = path + "\nГруппа из " + g.Files.Count + " одинаковых файлов · SHA-256 " + shortHash + "…";
                            listDup.Items.Add(item);
                        }
                    }
                    listDup.EndUpdate();
                    suppressDup = false;
                    SetBusy(false, false);
                    if (groups.Count == 0)
                    {
                        dupSummaryBase = "Дубликаты не найдены (учитываются файлы от 1 КБ)";
                    }
                    else
                    {
                        dupSummaryBase = "Групп: " + groups.Count + " · файлов: " + fileCount + " · можно освободить " + Core.FormatSize(wasted);
                    }
                    UpdateDupInfo();
                    lblStatus.ForeColor = Ui.TextMuted;
                    lblStatus.Text = groups.Count == 0
                        ? "Дубликаты не найдены."
                        : "Найдено групп дубликатов: " + groups.Count + ". Первые файлы в группах оставлены, остальные отмечены к удалению.";
                });
            }
            catch (Exception) { }
        }

        private void UpdateDupInfo()
        {
            if (lblDupInfo == null) return;
            long bytes = 0;
            int count = 0;
            if (listDup != null)
            {
                for (int i = 0; i < listDup.Items.Count; i++)
                {
                    if (!listDup.Items[i].Checked) continue;
                    DupEntry de = listDup.Items[i].Tag as DupEntry;
                    if (de != null) bytes += de.Size;
                    count++;
                }
            }
            lblDupInfo.Text = dupSummaryBase + (count > 0 ? " · отмечено: " + count + " (" + Core.FormatSize(bytes) + ")" : string.Empty);
            if (btnDupDelete != null) btnDupDelete.Enabled = !busy && count > 0;
        }

        private void DeleteSelectedDuplicates()
        {
            if (busy) return;
            List<ListViewItem> chosen = new List<ListViewItem>();
            long total = 0;
            for (int i = 0; i < listDup.Items.Count; i++)
            {
                ListViewItem it = listDup.Items[i];
                if (!it.Checked) continue;
                DupEntry de = it.Tag as DupEntry;
                if (de == null) continue;
                try
                {
                    FileInfo fi = new FileInfo(de.Path);
                    if (!fi.Exists) continue;
                    total += fi.Length;
                    chosen.Add(it);
                }
                catch (Exception) { }
            }
            if (chosen.Count == 0)
            {
                UpdateDupInfo();
                return;
            }
            string msg = "Безвозвратно удалить " + chosen.Count + " " + Plural(chosen.Count, new string[] { "файл", "файла", "файлов" }) + " на " + Core.FormatSize(total) + "?\n\nВ каждой группе оставлен один файл — при необходимости скопируйте его перед удалением остальных.";
            DialogResult answer = MessageBox.Show(this, msg, AppInfo.ProductName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            int deleted = 0;
            long freed = 0;
            for (int i = 0; i < chosen.Count; i++)
            {
                DupEntry de = chosen[i].Tag as DupEntry;
                if (de == null) continue;
                try
                {
                    FileInfo fi = new FileInfo(de.Path);
                    if (!fi.Exists) continue;
                    long len = fi.Length;
                    FileAttributes a = fi.Attributes;
                    if ((a & FileAttributes.ReadOnly) != 0) fi.Attributes = a & ~FileAttributes.ReadOnly;
                    fi.Delete();
                    deleted++;
                    freed += len;
                    listDup.Items.Remove(chosen[i]);
                }
                catch (Exception) { }
            }
            if (deleted > 0) Core.AppendHistory(Core.DefaultHistoryPath(), freed, deleted);
            dupSummaryBase = "Удалено: " + deleted + " " + Plural(deleted, new string[] { "файл", "файла", "файлов" }) + " · освобождено " + Core.FormatSize(freed);
            UpdateDupInfo();
            lblStatus.ForeColor = Ui.Good;
            lblStatus.Text = "Дубликаты: удалено " + deleted + " " + Plural(deleted, new string[] { "файл", "файла", "файлов" }) + " · освобождено " + Core.FormatSize(freed);
        }

        private void StartLargeSearch()
        {
            if (busy) return;
            string folder = (txtLargeFolder.Text ?? string.Empty).Trim();
            if (folder.Length == 0 || !Directory.Exists(folder))
            {
                MessageBox.Show(this, "Папка не найдена: " + folder, AppInfo.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetBusy(true, false);
            progress.Style = ProgressBarStyle.Marquee;
            lblStatus.ForeColor = Ui.TextMuted;
            lblStatus.Text = "Ищу большие файлы…";
            lblLargeInfo.Text = "Сканирование папки…";
            Thread worker = new Thread(delegate() { LargeWorker(folder); });
            worker.IsBackground = true;
            worker.Start();
        }

        private void LargeWorker(string folder)
        {
            List<LargeFile> files = Core.FindLargeFiles(folder, 50);
            long total = 0;
            for (int i = 0; i < files.Count; i++) total += files[i].Size;
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    listLarge.BeginUpdate();
                    listLarge.Items.Clear();
                    for (int i = 0; i < files.Count; i++)
                    {
                        LargeFile f = files[i];
                        ListViewItem item = new ListViewItem(Path.GetFileName(f.Path));
                        string dir = Path.GetDirectoryName(f.Path);
                        item.SubItems.Add(dir ?? string.Empty);
                        item.SubItems.Add(Core.FormatSize(f.Size));
                        item.SubItems.Add(f.ModifiedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm"));
                        item.Tag = f.Path;
                        item.ToolTipText = f.Path;
                        listLarge.Items.Add(item);
                    }
                    listLarge.EndUpdate();
                    SetBusy(false, false);
                    lblLargeInfo.Text = files.Count == 0
                        ? "Файлы не найдены"
                        : "Топ-" + files.Count + " самых больших файлов · всего " + Core.FormatSize(total);
                    lblStatus.ForeColor = Ui.TextMuted;
                    lblStatus.Text = "Готово. Дважды щёлкните по файлу, чтобы открыть его расположение.";
                });
            }
            catch (Exception) { }
        }

        private int IndexOfCategory(string id)
        {
            for (int i = 0; i < categories.Count; i++) if (categories[i].Id == id) return i;
            return -1;
        }

        private static string Plural(int n, string[] forms)
        {
            int a = Math.Abs(n) % 100;
            int b = a % 10;
            if (a > 10 && a < 20) return forms[2];
            if (b > 1 && b < 5) return forms[1];
            if (b == 1) return forms[0];
            return forms[2];
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (busy)
            {
                DialogResult r = MessageBox.Show(this, "Идёт операция. Закрыть окно после её завершения?", AppInfo.ProductName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) e.Cancel = true;
            }
        }

        private void ShowAbout()
        {
            using (AboutDialog dlg = new AboutDialog())
            {
                dlg.ShowDialog(this);
            }
        }
    }

    internal sealed class DocumentDialog : Form
    {
        public DocumentDialog(string title, string text)
        {
            Text = title + " — " + AppInfo.ProductName;
            Font = Ui.Base;
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            ClientSize = new Size(800, 620);
            MinimumSize = new Size(560, 420);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 56;
            bottom.BackColor = Ui.Bg;
            bottom.Padding = new Padding(16, 10, 16, 10);

            Button close = Ui.MakeButton("Закрыть", true);
            close.DialogResult = DialogResult.OK;
            close.Width = 110;
            close.Dock = DockStyle.Right;
            bottom.Controls.Add(close);

            Panel holder = new Panel();
            holder.Dock = DockStyle.Fill;
            holder.Padding = new Padding(16, 16, 16, 8);
            holder.BackColor = Ui.Bg;

            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.WordWrap = true;
            tb.BackColor = Color.White;
            tb.ForeColor = Ui.TextMain;
            tb.Font = new Font("Segoe UI", 9.5f);
            tb.Dock = DockStyle.Fill;
            tb.TabStop = false;
            tb.Text = (text ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "\r\n");
            holder.Controls.Add(tb);

            Controls.Add(holder);
            Controls.Add(bottom);
            CancelButton = close;
            AcceptButton = close;
        }
    }

    internal sealed class EulaDialog : Form
    {
        public EulaDialog()
        {
            Text = "Лицензионное соглашение — " + AppInfo.ProductName;
            Font = Ui.Base;
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            ClientSize = new Size(820, 640);
            MinimumSize = new Size(600, 460);
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ShowInTaskbar = false;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            Label intro = new Label();
            intro.Text = "Прежде чем начать: прочитайте и примите лицензионное соглашение.";
            intro.Font = Ui.Section;
            intro.ForeColor = Ui.TextMain;
            intro.AutoSize = false;
            intro.Height = 34;
            intro.Dock = DockStyle.Top;
            intro.Padding = new Padding(18, 12, 16, 0);
            intro.BackColor = Ui.Bg;

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 72;
            bottom.BackColor = Ui.Bg;
            bottom.Padding = new Padding(16, 10, 16, 12);

            CheckBox chk = new CheckBox();
            chk.Text = "Я принимаю условия лицензионного соглашения";
            chk.AutoSize = true;
            chk.Location = new Point(16, 24);
            chk.BackColor = Ui.Bg;
            chk.ForeColor = Ui.TextMain;
            chk.Anchor = AnchorStyles.Left | AnchorStyles.Top;

            Button decline = Ui.MakeButton("Отклонить", false);
            decline.Width = 110;
            decline.DialogResult = DialogResult.Cancel;
            decline.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            decline.Location = new Point(bottom.ClientSize.Width - 16 - decline.Width, 14);

            Button accept = Ui.MakeButton("Принять и продолжить", true);
            accept.Width = 180;
            accept.Enabled = false;
            accept.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            accept.Location = new Point(decline.Left - 10 - accept.Width, 14);
            accept.Click += delegate
            {
                DialogResult = DialogResult.OK;
                Close();
            };
            chk.CheckedChanged += delegate { accept.Enabled = chk.Checked; };

            bottom.Controls.Add(chk);
            bottom.Controls.Add(accept);
            bottom.Controls.Add(decline);

            Panel holder = new Panel();
            holder.Dock = DockStyle.Fill;
            holder.Padding = new Padding(16, 0, 16, 8);
            holder.BackColor = Ui.Bg;

            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.WordWrap = true;
            tb.BackColor = Color.White;
            tb.ForeColor = Ui.TextMain;
            tb.Font = new Font("Segoe UI", 9.5f);
            tb.Dock = DockStyle.Fill;
            tb.TabStop = false;
            tb.Text = Resources.Eula.Replace("\r\n", "\n").Replace("\n", "\r\n");
            holder.Controls.Add(tb);

            Controls.Add(holder);
            Controls.Add(bottom);
            Controls.Add(intro);
            CancelButton = decline;
        }
    }

    internal sealed class AboutDialog : Form
    {
        public AboutDialog()
        {
            Text = "О программе — " + AppInfo.ProductName;
            Font = Ui.Base;
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            ClientSize = new Size(640, 440);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            PictureBox logo = new PictureBox();
            logo.Location = new Point(24, 22);
            logo.Size = new Size(64, 64);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.BackColor = Ui.Bg;
            try
            {
                Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) logo.Image = ic.ToBitmap();
            }
            catch (Exception) { }

            Label name = new Label();
            name.Text = AppInfo.ProductName;
            name.Font = new Font("Segoe UI Semibold", 15f, FontStyle.Bold);
            name.AutoSize = true;
            name.Location = new Point(104, 20);
            name.BackColor = Ui.Bg;

            Label ver = new Label();
            ver.Text = "Версия " + AppInfo.Version + " · " + AppInfo.Author;
            ver.ForeColor = Ui.TextMuted;
            ver.AutoSize = true;
            ver.Location = new Point(106, 52);
            ver.BackColor = Ui.Bg;

            Label desc = new Label();
            desc.Text = "Чистовик — порядок в системе: очистка временных файлов и кэша, поиск дубликатов и больших файлов, безопасное уничтожение.\r\nРаботает офлайн: без рекламы, регистрации и телеметрии. Ничего не удаляется без вашего подтверждения.";
            desc.AutoSize = false;
            desc.Size = new Size(580, 56);
            desc.Location = new Point(24, 104);
            desc.BackColor = Ui.Bg;

            Label lic = new Label();
            lic.Text = "Лицензия MIT. Программа предоставляется бесплатно и «как есть», без гарантий.";
            lic.ForeColor = Ui.TextMuted;
            lic.AutoSize = false;
            lic.Size = new Size(580, 40);
            lic.Location = new Point(24, 162);
            lic.BackColor = Ui.Bg;

            Label docsTitle = new Label();
            docsTitle.Text = "Документы";
            docsTitle.Font = Ui.Section;
            docsTitle.AutoSize = true;
            docsTitle.Location = new Point(24, 214);
            docsTitle.BackColor = Ui.Bg;

            Button btnMit = Ui.MakeButton("Лицензия MIT", false);
            btnMit.Location = new Point(24, 244);
            btnMit.Size = new Size(150, 36);
            btnMit.Click += delegate { ShowDocument("Лицензия MIT", Resources.License); };

            Button btnEula = Ui.MakeButton("Лицензионное соглашение", false);
            btnEula.Location = new Point(184, 244);
            btnEula.Size = new Size(214, 36);
            btnEula.Click += delegate { ShowDocument("Лицензионное соглашение", Resources.Eula); };

            Button btnThird = Ui.MakeButton("Сторонние компоненты", false);
            btnThird.Location = new Point(408, 244);
            btnThird.Size = new Size(188, 36);
            btnThird.Click += delegate { ShowDocument("Сторонние компоненты", Resources.ThirdParty); };

            Label notes = new Label();
            notes.Text = "Исходный код и новые версии: github.com/Depechehu/chistovik";
            notes.ForeColor = Ui.TextMuted;
            notes.AutoSize = true;
            notes.Location = new Point(24, 312);
            notes.BackColor = Ui.Bg;

            Button close = Ui.MakeButton("Закрыть", true);
            close.DialogResult = DialogResult.OK;
            close.Location = new Point(ClientSize.Width - 16 - 120, 352);
            close.Size = new Size(120, 38);

            Controls.Add(logo);
            Controls.Add(name);
            Controls.Add(ver);
            Controls.Add(desc);
            Controls.Add(lic);
            Controls.Add(docsTitle);
            Controls.Add(btnMit);
            Controls.Add(btnEula);
            Controls.Add(btnThird);
            Controls.Add(notes);
            Controls.Add(close);
            AcceptButton = close;
            CancelButton = close;
        }

        private void ShowDocument(string title, string text)
        {
            using (DocumentDialog dlg = new DocumentDialog(title, text))
            {
                dlg.ShowDialog(this);
            }
        }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private static void WriteLine(string text)
        {
            try { Console.Out.WriteLine(text); } catch (Exception) { }
        }

        private static string CliHelp()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(AppInfo.ProductName + " " + AppInfo.Version + " — безопасная очистка Windows, поиск дубликатов и больших файлов.");
            sb.AppendLine();
            sb.AppendLine("Использование:");
            sb.AppendLine("  Chistovik.exe                 графический интерфейс");
            sb.AppendLine("  Chistovik.exe --scan          посчитать, сколько занимают разделы очистки");
            sb.AppendLine("  Chistovik.exe --clean         очистить разделы, отмеченные по умолчанию");
            sb.AppendLine("  Chistovik.exe --shred <файл>  перезаписать и удалить файл без возможности восстановления");
            sb.AppendLine("  Chistovik.exe --version       показать версию");
            sb.AppendLine("  Chistovik.exe --help          эта справка");
            sb.AppendLine();
            sb.AppendLine("Офлайн, без рекламы и телеметрии. Лицензия MIT.");
            return sb.ToString();
        }

        private static int RunCli(string[] args)
        {
            try { AttachConsole(-1); } catch (Exception) { }
            string cmd = args[0] == null ? string.Empty : args[0].Trim().ToLowerInvariant();
            if (cmd == "--version" || cmd == "-v")
            {
                WriteLine(AppInfo.ProductName + " " + AppInfo.Version);
                return 0;
            }
            if (cmd == "--help" || cmd == "-h" || cmd == "/?")
            {
                WriteLine(CliHelp());
                return 0;
            }
            if (cmd == "--scan")
            {
                List<CleanCategory> cats = Core.BuildDefaultCategories();
                long total = 0;
                int filesTotal = 0;
                for (int i = 0; i < cats.Count; i++)
                {
                    CleanCategory c = cats[i];
                    CleanScanResult r = Core.ScanCategory(c);
                    total += r.Bytes;
                    filesTotal += r.Files;
                    WriteLine(string.Format("{0,-38} {1,12}  файлов: {2}{3}", c.Title, Core.FormatSize(r.Bytes), r.Files, r.Error != null ? "  — " + r.Error : string.Empty));
                }
                WriteLine("Итого: " + Core.FormatSize(total) + " · файлов: " + filesTotal);
                return 0;
            }
            if (cmd == "--clean")
            {
                List<CleanCategory> cats = Core.BuildDefaultCategories();
                long freed = 0;
                int deleted = 0;
                for (int i = 0; i < cats.Count; i++)
                {
                    CleanCategory c = cats[i];
                    if (!c.DefaultChecked || c.Kind == CleanCategoryKind.RecycleBin) continue;
                    CleanResult r = Core.CleanCategory(c);
                    freed += r.FreedBytes;
                    deleted += r.DeletedFiles;
                    WriteLine(string.Format("{0,-38} {1,12}  файлов: {2}{3}", c.Title, Core.FormatSize(r.FreedBytes), r.DeletedFiles, r.Error != null ? "  — " + r.Error : string.Empty));
                }
                WriteLine("Освобождено: " + Core.FormatSize(freed) + " · удалено файлов: " + deleted);
                return 0;
            }
            if (cmd == "--shred")
            {
                if (args.Length < 2 || string.IsNullOrEmpty(args[1]))
                {
                    WriteLine("Укажите файл: Chistovik.exe --shred <файл>");
                    return 2;
                }
                bool ok = Core.ShredFile(args[1], 1);
                WriteLine(ok ? "Уничтожено: " + args[1] : "Не удалось уничтожить: " + args[1]);
                return ok ? 0 : 1;
            }
            WriteLine("Неизвестная команда: " + args[0]);
            WriteLine("Справка: Chistovik.exe --help");
            return 2;
        }

        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                Environment.ExitCode = RunCli(args);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!LicenseStore.EnsureAccepted()) return;
            Application.Run(new MainForm());
        }
    }
}
