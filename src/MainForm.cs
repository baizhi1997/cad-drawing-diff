using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CadDiffTool
{
    public class MainForm : Form
    {
        private TextBox txtOld;
        private TextBox txtNew;
        private TextBox txtOut;
        private TextBox txtLayer;
        private ComboBox cmbColor;
        private ComboBox cmbFont;
        private TextBox txtTextHeight;
        private TextBox txtTolerance;
        private TextBox txtClusterDist;
        private ComboBox cmbAlign;
        private TextBox txtIgnoreLayers;

        private CheckBox chkGeom;
        private CheckBox chkText;
        private CheckBox chkStyle;
        private CheckBox chkHidden;
        private CheckBox chkLayouts;
        private CheckBox chkDedup;
        private CheckBox chkSummary;

        private Button btnRun;
        private Button btnOpenAcad;
        private Button btnOpenDir;
        private Button btnExportCsv;

        private Label lblStatus;
        private DataGridView dgvDiffs;
        private TextBox txtLog;

        private DiffResult _lastResult;
        private string _lastOutPath;
        private bool _isRunning;

        private static readonly int[] ColorValues = new int[] { 1, 6, 4, 3, 5, 2 };
        private static readonly string[] FontValues = new string[] { "Microsoft YaHei", "SimSun", "SimHei", "FangSong" };

        public MainForm()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            this.Text = "CAD 图纸智能核对工具 (云线自动标注版)";
            this.Size = new Size(1020, 760);
            this.MinimumSize = new Size(880, 640);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            this.BackColor = Color.FromArgb(246, 248, 251);
            this.AllowDrop = true;

            Panel topPanel = new Panel();
            topPanel.Dock = DockStyle.Top;
            topPanel.Height = 305;
            topPanel.Padding = new Padding(12, 10, 12, 6);
            this.Controls.Add(topPanel);

            // Group 1: Files
            GroupBox grpFiles = new GroupBox();
            grpFiles.Text = " 1. 选择对比图纸（支持直接拖拽 DWG / DXF 文件到输入框） ";
            grpFiles.Dock = DockStyle.Top;
            grpFiles.Height = 118;
            topPanel.Controls.Add(grpFiles);

            txtOld = AddFileRow(grpFiles, "旧版图纸：", 24, true, delegate { AutoFillOutputPath(); });
            txtNew = AddFileRow(grpFiles, "新版图纸：", 54, true, delegate { AutoFillOutputPath(); });
            txtOut = AddFileRow(grpFiles, "输出图纸：", 84, false, null);

            // Group 2: Options
            GroupBox grpOpts = new GroupBox();
            grpOpts.Text = " 2. 云线标注与核对参数 ";
            grpOpts.Dock = DockStyle.Top;
            grpOpts.Height = 165;
            topPanel.Controls.Add(grpOpts);
            grpOpts.BringToFront();

            // Row 1 inside grpOpts
            AddLabel(grpOpts, "云线图层名：", 12, 26);
            txtLayer = new TextBox { Left = 96, Top = 23, Width = 140, Text = "REV_DIFF_CLOUD" };
            grpOpts.Controls.Add(txtLayer);

            AddLabel(grpOpts, "图层颜色：", 250, 26);
            cmbColor = new ComboBox { Left = 320, Top = 23, Width = 115, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbColor.Items.AddRange(new object[] { "1 - 红色 (推荐)", "6 - 洋红", "4 - 青色", "3 - 绿色", "5 - 蓝色", "2 - 黄色" });
            cmbColor.SelectedIndex = 0;
            grpOpts.Controls.Add(cmbColor);

            AddLabel(grpOpts, "标注字体：", 450, 26);
            cmbFont = new ComboBox { Left = 520, Top = 23, Width = 155, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbFont.Items.AddRange(new object[] { "微软雅黑 (中英推荐)", "宋体 (SimSun)", "黑体 (SimHei)", "仿宋 (FangSong)" });
            cmbFont.SelectedIndex = 0;
            grpOpts.Controls.Add(cmbFont);

            AddLabel(grpOpts, "字高(0=自动)：", 690, 26);
            txtTextHeight = new TextBox { Left = 788, Top = 23, Width = 75, Text = "0" };
            grpOpts.Controls.Add(txtTextHeight);

            // Row 2 inside grpOpts
            AddLabel(grpOpts, "坐标容差：", 12, 58);
            txtTolerance = new TextBox { Left = 96, Top = 55, Width = 75, Text = "0.1" };
            grpOpts.Controls.Add(txtTolerance);

            AddLabel(grpOpts, "聚云距离(0=自动)：", 185, 58);
            txtClusterDist = new TextBox { Left = 308, Top = 55, Width = 75, Text = "0" };
            grpOpts.Controls.Add(txtClusterDist);

            AddLabel(grpOpts, "对齐模式：", 398, 58);
            cmbAlign = new ComboBox { Left = 472, Top = 55, Width = 165, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbAlign.Items.AddRange(new object[] { "原坐标直接核对", "自动对齐外框/整体平移" });
            cmbAlign.SelectedIndex = 0;
            grpOpts.Controls.Add(cmbAlign);

            AddLabel(grpOpts, "忽略图层(逗号)：", 650, 58);
            txtIgnoreLayers = new TextBox { Left = 755, Top = 55, Width = 205, Text = "" };
            grpOpts.Controls.Add(txtIgnoreLayers);

            // Row 3 checkboxes
            chkGeom = new CheckBox { Left = 14, Top = 90, Width = 185, Text = "核对几何图形与块(含分解)", Checked = true };
            chkText = new CheckBox { Left = 205, Top = 90, Width = 185, Text = "核对文字、属性与尺寸标注", Checked = true };
            chkDedup = new CheckBox { Left = 398, Top = 90, Width = 195, Text = "合并完全重叠的重复图元", Checked = true };
            chkSummary = new CheckBox { Left = 602, Top = 90, Width = 195, Text = "在图面右侧生成变更汇总表", Checked = true };
            grpOpts.Controls.AddRange(new Control[] { chkGeom, chkText, chkDedup, chkSummary });

            // Row 4 checkboxes
            chkStyle = new CheckBox { Left = 14, Top = 118, Width = 215, Text = "同时检查图层/颜色/线型属性变化", Checked = false };
            chkHidden = new CheckBox { Left = 235, Top = 118, Width = 160, Text = "包含隐藏/冻结图层", Checked = false };
            chkLayouts = new CheckBox { Left = 398, Top = 118, Width = 185, Text = "同时核对布局空间(Layouts)", Checked = false };
            grpOpts.Controls.AddRange(new Control[] { chkStyle, chkHidden, chkLayouts });

            // Action Bar
            Panel actionBar = new Panel();
            actionBar.Dock = DockStyle.Top;
            actionBar.Height = 52;
            actionBar.Padding = new Padding(12, 4, 12, 6);
            this.Controls.Add(actionBar);
            actionBar.BringToFront();

            btnRun = new Button();
            btnRun.Text = "开始核对并生成云线标注";
            btnRun.Left = 12;
            btnRun.Top = 6;
            btnRun.Width = 220;
            btnRun.Height = 36;
            btnRun.BackColor = Color.FromArgb(24, 108, 214);
            btnRun.ForeColor = Color.White;
            btnRun.FlatStyle = FlatStyle.Flat;
            btnRun.FlatAppearance.BorderSize = 0;
            btnRun.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            btnRun.Cursor = Cursors.Hand;
            btnRun.Click += OnRunClick;
            actionBar.Controls.Add(btnRun);

            btnOpenAcad = CreateSecondaryBtn("在 AutoCAD 中打开结果图", 246, 185, OnOpenAcadClick);
            btnOpenDir = CreateSecondaryBtn("打开输出文件夹", 442, 130, OnOpenDirClick);
            btnExportCsv = CreateSecondaryBtn("导出变更明细 (CSV)", 584, 150, OnExportCsvClick);
            btnOpenAcad.Enabled = false;
            btnOpenDir.Enabled = false;
            btnExportCsv.Enabled = false;
            actionBar.Controls.AddRange(new Control[] { btnOpenAcad, btnOpenDir, btnExportCsv });

            // Status strip label
            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Top;
            lblStatus.Height = 28;
            lblStatus.Padding = new Padding(14, 4, 12, 4);
            lblStatus.BackColor = Color.FromArgb(232, 238, 247);
            lblStatus.ForeColor = Color.FromArgb(30, 50, 80);
            lblStatus.Text = "就绪：请选择旧版图纸和新版图纸（支持 DWG / DXF）。";
            this.Controls.Add(lblStatus);
            lblStatus.BringToFront();

            // Split container for Results Grid + Log
            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.SplitterDistance = 240;
            split.Panel1MinSize = 120;
            split.Panel2MinSize = 70;
            split.Padding = new Padding(12, 6, 12, 10);
            this.Controls.Add(split);
            split.BringToFront();

            dgvDiffs = new DataGridView();
            dgvDiffs.Dock = DockStyle.Fill;
            dgvDiffs.ReadOnly = true;
            dgvDiffs.AllowUserToAddRows = false;
            dgvDiffs.AllowUserToDeleteRows = false;
            dgvDiffs.RowHeadersVisible = false;
            dgvDiffs.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvDiffs.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            dgvDiffs.BackgroundColor = Color.White;
            dgvDiffs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "序号", FillWeight = 8 });
            dgvDiffs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "变动类型", FillWeight = 10 });
            dgvDiffs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "所在空间", FillWeight = 12 });
            dgvDiffs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "中心坐标 (X, Y)", FillWeight = 18 });
            dgvDiffs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "包含图元", FillWeight = 10 });
            dgvDiffs.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "变更内容说明", FillWeight = 42 });
            split.Panel1.Controls.Add(dgvDiffs);

            txtLog = new TextBox();
            txtLog.Dock = DockStyle.Fill;
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(250, 250, 252);
            txtLog.Font = new Font("Consolas", 9f);
            split.Panel2.Controls.Add(txtLog);
        }

        private Button CreateSecondaryBtn(string text, int left, int width, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.Left = left;
            b.Top = 6;
            b.Width = width;
            b.Height = 36;
            b.FlatStyle = FlatStyle.System;
            b.Click += onClick;
            return b;
        }

        private void AddLabel(Control parent, string text, int left, int top)
        {
            Label lbl = new Label { Left = left, Top = top, AutoSize = true, Text = text };
            parent.Controls.Add(lbl);
        }

        private TextBox AddFileRow(Control parent, string caption, int top, bool isOpenDialog, Action onChanged)
        {
            Label lbl = new Label { Left = 12, Top = top + 3, Width = 80, Text = caption };
            TextBox tb = new TextBox { Left = 96, Top = top, Width = 770, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            tb.AllowDrop = true;
            tb.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            tb.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    tb.Text = files[0];
                    if (onChanged != null) onChanged();
                }
            };

            Button btn = new Button { Left = 876, Top = top - 1, Width = 84, Height = 25, Text = "浏览...", Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btn.Click += delegate
            {
                if (isOpenDialog)
                {
                    using (OpenFileDialog dlg = new OpenFileDialog())
                    {
                        dlg.Filter = "CAD 图纸 (*.dwg;*.dxf)|*.dwg;*.dxf|DWG 文件 (*.dwg)|*.dwg|DXF 文件 (*.dxf)|*.dxf|所有文件 (*.*)|*.*";
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            tb.Text = dlg.FileName;
                            if (onChanged != null) onChanged();
                        }
                    }
                }
                else
                {
                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Filter = "DWG 文件 (*.dwg)|*.dwg|DXF 文件 (*.dxf)|*.dxf";
                        if (!string.IsNullOrEmpty(tb.Text))
                        {
                            dlg.InitialDirectory = Path.GetDirectoryName(tb.Text);
                            dlg.FileName = Path.GetFileName(tb.Text);
                        }
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            tb.Text = dlg.FileName;
                        }
                    }
                }
            };

            parent.Controls.Add(lbl);
            parent.Controls.Add(tb);
            parent.Controls.Add(btn);
            return tb;
        }

        private void AutoFillOutputPath()
        {
            string newPath = txtNew.Text.Trim();
            if (string.IsNullOrEmpty(newPath)) return;
            string dir = Path.GetDirectoryName(newPath);
            string stem = Path.GetFileNameWithoutExtension(newPath);
            string ext = Path.GetExtension(newPath);
            if (string.IsNullOrEmpty(ext)) ext = ".dwg";
            if (string.IsNullOrEmpty(txtOut.Text.Trim()) || txtOut.Text.Contains("_核对标注"))
            {
                txtOut.Text = Path.Combine(dir ?? "", stem + "_核对标注" + ext);
            }
        }

        private void AppendLog(string msg)
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action<string>(AppendLog), msg);
                return;
            }
            txtLog.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, msg));
        }

        private void OnRunClick(object sender, EventArgs e)
        {
            if (_isRunning) return;

            string oldPath = txtOld.Text.Trim().Trim('"');
            string newPath = txtNew.Text.Trim().Trim('"');
            string outPath = txtOut.Text.Trim().Trim('"');

            if (!File.Exists(oldPath))
            {
                MessageBox.Show(this, "请先选择有效的旧版图纸文件！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!File.Exists(newPath))
            {
                MessageBox.Show(this, "请先选择有效的新版图纸文件！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(outPath))
            {
                AutoFillOutputPath();
                outPath = txtOut.Text.Trim();
            }
            if (string.Equals(Path.GetFullPath(oldPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFullPath(newPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "输出图纸路径不能覆盖原图，请使用不同的文件名（例如 *_核对标注.dwg）！", "安全提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!chkGeom.Checked && !chkText.Checked)
            {
                MessageBox.Show(this, "请至少勾选“几何图形与块”或“文字、属性与尺寸标注”之一。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            DiffOptions opts = new DiffOptions();
            opts.LayerName = string.IsNullOrEmpty(txtLayer.Text.Trim()) ? "REV_DIFF_CLOUD" : txtLayer.Text.Trim();
            opts.LayerColor = ColorValues[Math.Max(0, cmbColor.SelectedIndex)];
            opts.FontName = FontValues[Math.Max(0, cmbFont.SelectedIndex)];
            opts.TextHeight = ParseDoubleOrZero(txtTextHeight.Text);
            opts.Tolerance = ParseDoubleOrDefault(txtTolerance.Text, 0.1);
            opts.ClusterDistance = ParseDoubleOrZero(txtClusterDist.Text);
            opts.Alignment = cmbAlign.SelectedIndex == 1 ? AlignmentMode.AutoBounds : AlignmentMode.Exact;
            opts.IgnoredLayersCsv = txtIgnoreLayers.Text.Trim();
            opts.CheckGeometry = chkGeom.Checked;
            opts.CheckTextAndDim = chkText.Checked;
            opts.CheckLayerColorLinetype = chkStyle.Checked;
            opts.IncludeHiddenLayers = chkHidden.Checked;
            opts.IncludeLayouts = chkLayouts.Checked;
            opts.DeduplicateOverlapping = chkDedup.Checked;
            opts.DrawSummaryTable = chkSummary.Checked;

            _isRunning = true;
            btnRun.Enabled = false;
            btnOpenAcad.Enabled = false;
            btnOpenDir.Enabled = false;
            btnExportCsv.Enabled = false;
            dgvDiffs.Rows.Clear();
            txtLog.Clear();
            lblStatus.Text = "正在核对图纸，请稍候...";

            Thread worker = new Thread(delegate()
            {
                try
                {
                    DiffResult res = AcadRunner.RunCompareAndMarkup(oldPath, newPath, outPath, opts, AppendLog);
                    this.BeginInvoke(new Action(delegate()
                    {
                        OnCompareSuccess(res, outPath, opts);
                    }));
                }
                catch (Exception ex)
                {
                    this.BeginInvoke(new Action(delegate()
                    {
                        OnCompareFailed(ex);
                    }));
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void OnCompareSuccess(DiffResult res, string outPath, DiffOptions opts)
        {
            _isRunning = false;
            _lastResult = res;
            _lastOutPath = outPath;
            btnRun.Enabled = true;
            btnOpenAcad.Enabled = File.Exists(outPath);
            btnOpenDir.Enabled = File.Exists(outPath);
            btnExportCsv.Enabled = res.Clusters.Count > 0;

            for (int i = 0; i < res.Clusters.Count; i++)
            {
                DiffCluster c = res.Clusters[i];
                string kindCn = c.DominantKind == DiffKind.Added ? "新增" : (c.DominantKind == DiffKind.Deleted ? "删除" : "修改");
                dgvDiffs.Rows.Add(
                    "#" + c.Index,
                    kindCn,
                    c.Space,
                    string.Format(CultureInfo.InvariantCulture, "({0:F1}, {1:F1})", c.Cx, c.Cy),
                    c.Items.Count,
                    c.DetailSummary);
            }

            lblStatus.Text = string.Format(
                "核对完成：匹配 {0} 处 | 新增 {1} | 删除 {2} | 修改 {3} | 共生成 {4} 个云线标注（图层: {5}, 字高: {6:F2}）",
                res.MatchedCount, res.AddedCount, res.DeletedCount, res.ModifiedCount,
                res.Clusters.Count, opts.LayerName, res.ResolvedTextHeight);

            if (!string.IsNullOrEmpty(res.AlignmentHint))
            {
                AppendLog(res.AlignmentHint);
                MessageBox.Show(this, res.AlignmentHint, "对齐提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (res.Clusters.Count == 0)
            {
                MessageBox.Show(this, "两张图纸图面完全一致，未发现差异。", "核对结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OnCompareFailed(Exception ex)
        {
            _isRunning = false;
            btnRun.Enabled = true;
            lblStatus.Text = "核对失败: " + ex.Message;
            AppendLog("错误详情: " + ex.ToString());
            MessageBox.Show(this, ex.Message, "核对失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void OnOpenAcadClick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_lastOutPath) || !File.Exists(_lastOutPath)) return;
            try
            {
                Process.Start(new ProcessStartInfo(_lastOutPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开文件: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenDirClick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_lastOutPath) || !File.Exists(_lastOutPath)) return;
            try
            {
                Process.Start("explorer.exe", "/select,\"" + _lastOutPath + "\"");
            }
            catch { }
        }

        private void OnExportCsvClick(object sender, EventArgs e)
        {
            if (_lastResult == null) return;
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "CSV 表格 (*.csv)|*.csv";
                dlg.FileName = Path.GetFileNameWithoutExtension(_lastOutPath ?? "diff") + "_变更明细.csv";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("序号,变动类型,空间,中心X,中心Y,图元数量,变更说明");
                    for (int i = 0; i < _lastResult.Clusters.Count; i++)
                    {
                        DiffCluster c = _lastResult.Clusters[i];
                        string kindCn = c.DominantKind == DiffKind.Added ? "新增" : (c.DominantKind == DiffKind.Deleted ? "删除" : "修改");
                        sb.AppendLine(string.Format(
                            CultureInfo.InvariantCulture,
                            "{0},{1},{2},{3:F2},{4:F2},{5},\"{6}\"",
                            c.Index, kindCn, c.Space, c.Cx, c.Cy, c.Items.Count,
                            (c.DetailSummary ?? "").Replace("\"", "\"\"")));
                    }
                    File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                    MessageBox.Show(this, "CSV 明细已导出: " + dlg.FileName, "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private static double ParseDoubleOrZero(string s)
        {
            double v;
            if (double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0)
                return v;
            return 0.0;
        }

        private static double ParseDoubleOrDefault(string s, double defVal)
        {
            double v;
            if (double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0)
                return v;
            return defVal;
        }
    }
}
