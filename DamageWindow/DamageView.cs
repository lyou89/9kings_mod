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
            double[] enemyAmounts)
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
            out double[] enemyAmounts)
        {
            lock (Gate)
            {
                allyReceivers = _allyReceivers;
                allyAuthors = _allyAuthors;
                allyAmounts = _allyAmounts;
                enemyReceivers = _enemyReceivers;
                enemyAuthors = _enemyAuthors;
                enemyAmounts = _enemyAmounts;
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
        private readonly DataGridView _allies = CreateGrid();
        private readonly DataGridView _enemies = CreateGrid();

        public DamageForm()
        {
            Text = "9 Kings damage";
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            Width = 1100;
            Height = 720;
            MinimumSize = new System.Drawing.Size(640, 360);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            layout.Controls.Add(new Label
            {
                Text = "Allies damaged by each enemy type",
                AutoSize = true,
                Padding = new Padding(6, 6, 6, 2)
            }, 0, 0);
            layout.Controls.Add(_allies, 0, 1);
            layout.Controls.Add(new Label
            {
                Text = "Enemies damaged by each ally type",
                AutoSize = true,
                Padding = new Padding(6, 6, 6, 2)
            }, 0, 2);
            layout.Controls.Add(_enemies, 0, 3);
            Controls.Add(layout);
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
                DamageView.Copy(out string[] allyReceivers, out string[] allyAuthors, out double[] allyAmounts, out string[] enemyReceivers, out string[] enemyAuthors, out double[] enemyAmounts);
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
                BorderStyle = BorderStyle.None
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
            int scroll = -1;
            if (grid.IsHandleCreated && grid.Rows.Count > 0)
            {
                try
                {
                    scroll = grid.FirstDisplayedScrollingRowIndex;
                }
                catch (InvalidOperationException)
                {
                    scroll = -1;
                }
            }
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

            if (scroll >= 0 && scroll < grid.Rows.Count)
            {
                try
                {
                    grid.FirstDisplayedScrollingRowIndex = scroll;
                }
                catch (InvalidOperationException)
                {
                }
            }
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
