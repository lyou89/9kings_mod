using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace NineKings.DamageWindow
{
    public static class DamageView
    {
        private static readonly object Gate = new object();
        private static DamageForm _form;
        private static Thread _thread;
        private static bool _pendingVisible = true;
        public static string LastError { get; private set; }
        public static Action<string> Report;
        private static string[] _allyReceivers = Array.Empty<string>();
        private static string[] _allyAuthors = Array.Empty<string>();
        private static double[] _allyAmounts = Array.Empty<double>();
        private static string[] _enemyReceivers = Array.Empty<string>();
        private static string[] _enemyAuthors = Array.Empty<string>();
        private static double[] _enemyAmounts = Array.Empty<double>();
        private static string _header = "Waiting for a run.    Space pauses";
        private static string _allyCaption = "Allies";
        private static string _enemyCaption = "Enemies";
        private static string[] _allyCells = Array.Empty<string>();
        private static string[] _enemyCells = Array.Empty<string>();

        public static void Start()
        {
            if (_thread != null)
                return;

            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "NineKings damage"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public static void SetVisible(bool visible)
        {
            DamageForm form = ArmVisible(visible);
            if (form == null)
                return;

            form.BeginInvoke(new Action(() => form.ApplyVisible(visible)));
        }

        public static void Apply(
            string[] allyReceivers,
            string[] allyAuthors,
            double[] allyAmounts,
            string[] enemyReceivers,
            string[] enemyAuthors,
            double[] enemyAmounts,
            string header,
            string allyCaption,
            string enemyCaption,
            string[] allyCells,
            string[] enemyCells)
        {
            DamageForm form;
            lock (Gate)
            {
                _allyReceivers = allyReceivers ?? Array.Empty<string>();
                _allyAuthors = allyAuthors ?? Array.Empty<string>();
                _allyAmounts = allyAmounts ?? Array.Empty<double>();
                _enemyReceivers = enemyReceivers ?? Array.Empty<string>();
                _enemyAuthors = enemyAuthors ?? Array.Empty<string>();
                _enemyAmounts = enemyAmounts ?? Array.Empty<double>();
                _header = header ?? "";
                _allyCaption = allyCaption ?? "";
                _enemyCaption = enemyCaption ?? "";
                _allyCells = allyCells ?? Array.Empty<string>();
                _enemyCells = enemyCells ?? Array.Empty<string>();
                form = ReadyForm();
            }

            if (form == null)
                return;

            form.BeginInvoke(new Action(form.ApplyPending));
        }

        internal static void Bind(DamageForm form)
        {
            lock (Gate)
                _form = form;
        }

        internal static void Flush(DamageForm form)
        {
            bool visible;
            lock (Gate)
                visible = _pendingVisible;

            form.ApplyVisible(visible);
            form.ApplyPending();
        }

        internal static void Copy(
            out string[] allyReceivers,
            out string[] allyAuthors,
            out double[] allyAmounts,
            out string[] enemyReceivers,
            out string[] enemyAuthors,
            out double[] enemyAmounts,
            out string header,
            out string allyCaption,
            out string enemyCaption,
            out string[] allyCells,
            out string[] enemyCells)
        {
            lock (Gate)
            {
                allyReceivers = _allyReceivers;
                allyAuthors = _allyAuthors;
                allyAmounts = _allyAmounts;
                enemyReceivers = _enemyReceivers;
                enemyAuthors = _enemyAuthors;
                enemyAmounts = _enemyAmounts;
                header = _header;
                allyCaption = _allyCaption;
                enemyCaption = _enemyCaption;
                allyCells = _allyCells;
                enemyCells = _enemyCells;
            }
        }

        internal static void Note(Exception ex)
        {
            if (ex == null || LastError != null)
                return;
            LastError = ex.ToString();
            Report?.Invoke(LastError);
        }

        private static void Run()
        {
            try
            {
                Report?.Invoke("Damage window thread started.");
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetHighDpiMode(HighDpiMode.SystemAware);
                Application.Run(new DamageForm());
            }
            catch (Exception ex)
            {
                Note(ex);
            }
        }

        private static DamageForm ArmVisible(bool visible)
        {
            lock (Gate)
            {
                _pendingVisible = visible;
                return ReadyForm();
            }
        }

        private static DamageForm ReadyForm()
        {
            return _form != null && _form.IsHandleCreated && !_form.IsDisposed ? _form : null;
        }
    }

    public sealed class DamageForm : Form
    {
        private const int GridRowHeight = 22;
        private const int GridHeaderHeight = 28;
        private const int AllyRowCount = 7;

        private static readonly string[] RosterHeaders =
        {
            "Troop", "x", "alive", "avghp_init", "avghp", "atk", "spd", "hits", "dmg", "mov", "recv"
        };

        private readonly Label _header = MakeLabel();
        private readonly Label _allyCaption = MakeLabel();
        private readonly Label _enemyCaption = MakeLabel();
        private readonly Label _allyDamageCaption = MakeLabel();
        private readonly Label _enemyDamageCaption = MakeLabel();
        private readonly DataGridView _allyRoster = CreateGrid();
        private readonly DataGridView _enemyRoster = CreateGrid();
        private readonly DataGridView _allies = CreateGrid();
        private readonly DataGridView _enemies = CreateGrid();
        private readonly TableLayoutPanel _layout;

        public DamageForm()
        {
            Text = "9 Kings";
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            Width = 1400;
            Height = 900;
            MinimumSize = new System.Drawing.Size(900, 480);
            _allyDamageCaption.Text = "Allies damaged by each enemy type";
            _enemyDamageCaption.Text = "Enemies damaged by each ally type";

            _layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 3
            };
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _layout.RowStyles.Add(new RowStyle(SizeType.Absolute, AllyRowHeight()));
            _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _header.Dock = DockStyle.Fill;
            _layout.Controls.Add(_header, 0, 0);
            _layout.SetColumnSpan(_header, 2);
            _layout.Controls.Add(Quadrant(_allyCaption, _allyRoster), 0, 1);
            _layout.Controls.Add(Quadrant(_allyDamageCaption, _allies), 1, 1);
            _layout.Controls.Add(Quadrant(_enemyCaption, _enemyRoster), 0, 2);
            _layout.Controls.Add(Quadrant(_enemyDamageCaption, _enemies), 1, 2);
            Controls.Add(_layout);
            DamageView.Bind(this);
        }

        internal void ApplyVisible(bool visible)
        {
            if (visible)
            {
                Show();
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                TopMost = true;
                BringToFront();
            }
            else
            {
                Hide();
            }
        }

        internal void ApplyPending()
        {
            try
            {
                DamageView.Copy(
                    out string[] allyReceivers, out string[] allyAuthors, out double[] allyAmounts,
                    out string[] enemyReceivers, out string[] enemyAuthors, out double[] enemyAmounts,
                    out string header, out string allyCaption, out string enemyCaption,
                    out string[] allyCells, out string[] enemyCells);
                _header.Text = header;
                _allyCaption.Text = allyCaption;
                _enemyCaption.Text = enemyCaption;
                FillRoster(_allyRoster, allyCells);
                FillRoster(_enemyRoster, enemyCells);
                Fill(_allies, allyReceivers, allyAuthors, allyAmounts);
                Fill(_enemies, enemyReceivers, enemyAuthors, enemyAmounts);
            }
            catch (Exception ex)
            {
                DamageView.Note(ex);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _layout.RowStyles[1] = new RowStyle(SizeType.Absolute, AllyRowHeight());
            DamageView.Flush(this);
            DamageView.Report?.Invoke("Damage window is open.");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            base.OnFormClosing(e);
        }

        private static Label MakeLabel()
        {
            return new Label
            {
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(6, 6, 6, 2)
            };
        }

        private static Panel Quadrant(Label caption, DataGridView grid)
        {
            var panel = new Panel { Dock = DockStyle.Fill };
            panel.Controls.Add(grid);
            panel.Controls.Add(caption);
            return panel;
        }

        private int AllyRowHeight()
        {
            int caption = Math.Max(_allyCaption.PreferredHeight, _allyDamageCaption.PreferredHeight);
            return caption + GridHeaderHeight + (GridRowHeight * AllyRowCount) + SystemInformation.HorizontalScrollBarHeight + 2;
        }

        private static void FillRoster(DataGridView grid, string[] cells)
        {
            if (grid.Columns.Count != RosterHeaders.Length)
            {
                grid.Columns.Clear();
                for (int i = 0; i < RosterHeaders.Length; i++)
                    grid.Columns.Add("roster" + i.ToString(CultureInfo.InvariantCulture), RosterHeaders[i]);
            }

            int scroll = ReadScroll(grid);
            int width = RosterHeaders.Length;
            int count = cells == null ? 0 : cells.Length / width;
            grid.Rows.Clear();
            for (int row = 0; row < count; row++)
            {
                var values = new object[width];
                for (int column = 0; column < width; column++)
                    values[column] = cells[row * width + column] ?? "";
                grid.Rows.Add(values);
            }

            RestoreScroll(grid, scroll);
        }

        private static int ReadScroll(DataGridView grid)
        {
            if (!grid.IsHandleCreated || grid.Rows.Count == 0)
                return -1;
            try
            {
                return grid.FirstDisplayedScrollingRowIndex;
            }
            catch (InvalidOperationException)
            {
                return -1;
            }
        }

        private static void RestoreScroll(DataGridView grid, int scroll)
        {
            if (scroll < 0 || scroll >= grid.Rows.Count)
                return;
            try
            {
                grid.FirstDisplayedScrollingRowIndex = scroll;
            }
            catch (InvalidOperationException)
            {
            }
        }

        private static DataGridView CreateGrid()
        {
            return new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
                BackgroundColor = System.Drawing.SystemColors.Window,
                BorderStyle = BorderStyle.None,
                RowTemplate = { Height = GridRowHeight },
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = GridHeaderHeight
            };
        }

        private static void Fill(DataGridView grid, string[] receivers, string[] authors, double[] amounts)
        {
            var rows = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);
            var authorOrder = new List<string>();
            var seenAuthors = new HashSet<string>(StringComparer.Ordinal);
            int count = receivers == null ? 0 : receivers.Length;
            if (authors != null && authors.Length < count)
                count = authors.Length;
            if (amounts != null && amounts.Length < count)
                count = amounts.Length;

            for (int i = 0; i < count; i++)
            {
                string receiver = receivers[i] ?? "";
                string author = authors[i] ?? "";
                if (!rows.TryGetValue(receiver, out Dictionary<string, double> row))
                {
                    row = new Dictionary<string, double>(StringComparer.Ordinal);
                    rows.Add(receiver, row);
                }

                row[author] = amounts[i];
                if (seenAuthors.Add(author))
                    authorOrder.Add(author);
            }

            authorOrder.Sort(StringComparer.Ordinal);
            int scroll = ReadScroll(grid);
            if (!ColumnsMatch(grid, authorOrder))
            {
                grid.Columns.Clear();
                grid.Columns.Add("troop", "Troop");
                for (int i = 0; i < authorOrder.Count; i++)
                    grid.Columns.Add("author" + i.ToString(CultureInfo.InvariantCulture), authorOrder[i]);
                grid.Columns.Add("total", "Total");
            }

            var names = new List<string>(rows.Keys);
            names.Sort((left, right) =>
            {
                int byTotal = Sum(rows[right]).CompareTo(Sum(rows[left]));
                return byTotal != 0 ? byTotal : string.Compare(left, right, StringComparison.Ordinal);
            });

            grid.Rows.Clear();
            foreach (string name in names)
            {
                Dictionary<string, double> row = rows[name];
                var values = new object[authorOrder.Count + 2];
                values[0] = name;
                double total = 0d;
                for (int i = 0; i < authorOrder.Count; i++)
                {
                    row.TryGetValue(authorOrder[i], out double amount);
                    total += amount;
                    values[i + 1] = amount <= 0d ? "" : Format(amount);
                }

                values[values.Length - 1] = Format(total);
                grid.Rows.Add(values);
            }

            RestoreScroll(grid, scroll);
        }

        private static bool ColumnsMatch(DataGridView grid, List<string> authors)
        {
            if (grid.Columns.Count != authors.Count + 2)
                return false;
            if (grid.Columns[0].Name != "troop" || grid.Columns[grid.Columns.Count - 1].Name != "total")
                return false;
            for (int i = 0; i < authors.Count; i++)
            {
                if (grid.Columns[i + 1].HeaderText != authors[i])
                    return false;
            }

            return true;
        }

        private static double Sum(Dictionary<string, double> row)
        {
            double total = 0d;
            foreach (double amount in row.Values)
                total += amount;
            return total;
        }

        private static string Format(double value)
        {
            return Math.Round(value).ToString("N0", CultureInfo.InvariantCulture);
        }
    }
}
