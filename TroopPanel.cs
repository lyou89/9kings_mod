using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Core;
using Core.Entities;
using Core.Itens;
using Gameplay;
using GameplayInterface;
using Policies;
using UnityEngine;
using Core.Kingdoms;

using Il2CppInterop.Runtime;

namespace NineKings
{
    public sealed class TroopPanel : MonoBehaviour
    {
        private const float RefreshSeconds = 0.2f;

        private float _nextRefresh;
        private static string HeaderText = "Waiting for a run.    Space pauses";
        private static string AllyCaption = "Allies";
        private static string EnemyCaption = "Enemies";
        private static string[] AllyCells = Array.Empty<string>();
        private static string[] EnemyCells = Array.Empty<string>();
        private static readonly List<string> AllyExtraOrder = new List<string>();
        private static readonly List<string> EnemyExtraOrder = new List<string>();
        private static readonly Dictionary<string, Row> AllyExtras = new Dictionary<string, Row>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Row> EnemyExtras = new Dictionary<string, Row>(StringComparer.Ordinal);
        private bool _policiesLogged;
        private bool _policiesWarned;
        private bool _poolsWarned;
        private readonly HashSet<IntPtr> _loggedPools = new HashSet<IntPtr>();
        private int _snapWave = int.MinValue;
        private int _archivedWave = int.MinValue;
        private bool _snapLocked;
        private int _bestUnits;
        private int _lastSeenUnits = -1;
        private int _stableTicks;
        private bool _paused;
        private float _savedTimeScale = 1f;
        private SideSummary _initialAllies;
        private SideSummary _initialEnemies;
        private static readonly object LabelGate = new object();
        private static readonly Dictionary<IntPtr, string> Labels = new Dictionary<IntPtr, string>();

        private void Update()
        {
            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.LeftAlt) && NineKingsPlugin.ShowPanel != null)
            {
                NineKingsPlugin.ShowPanel.Value = !NineKingsPlugin.ShowPanel.Value;
                NineKingsPlugin.LogSource?.LogInfo($"Damage window {(NineKingsPlugin.ShowPanel.Value ? "shown" : "hidden")}.");
                DamageWindowHost.Sync(PanelVisible());
            }

            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.Space))
                TogglePause();

            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.F11))
                KillEnemyTroops();

            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.F6))
                RestoreLatestRound();

            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.F7))
                AddTroopsToPlots();

            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.F10))
                ShowPolicyView();

            if (BepInEx.UnityInput.Current.GetKeyDown(KeyCode.RightAlt))
                AddAttackSpeedToPlots(1.1d);

            if (Time.unscaledTime < _nextRefresh)
                return;

            _nextRefresh = Time.unscaledTime + RefreshSeconds;
            Refresh();
        }

        private void LateUpdate()
        {
            if (_paused && Time.timeScale != 0f)
                Time.timeScale = 0f;
        }

        private void OnDestroy()
        {
            if (!_paused)
                return;

            Time.timeScale = _savedTimeScale;
            AudioListener.pause = false;
        }

        private void TogglePause()
        {
            _paused = !_paused;
            if (_paused)
            {
                _savedTimeScale = Time.timeScale;
                if (_savedTimeScale <= 0f)
                    _savedTimeScale = 1f;
                Time.timeScale = 0f;
                AudioListener.pause = true;
                NineKingsPlugin.LogSource?.LogInfo("Game paused. Space resumes.");
            }
            else
            {
                Time.timeScale = _savedTimeScale;
                AudioListener.pause = false;
                NineKingsPlugin.LogSource?.LogInfo($"Game resumed at speed {_savedTimeScale}.");
            }

            Render();
            DamageWindowHost.Sync(PanelVisible());
        }

        private void ShowPolicyView()
        {
            try
            {
                if (Wave.Data == null)
                {
                    NineKingsPlugin.LogSource?.LogInfo("F10 ignored: not in a run.");
                    return;
                }

                GameplayUI_PolicyView view = GameplayUI.PolicyView;
                if (view == null)
                {
                    NineKingsPlugin.LogSource?.LogInfo("F10 ignored: policy UI is not available.");
                    return;
                }

                view.Show();
                NineKingsPlugin.LogSource?.LogInfo("F10 opened the policy UI.");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogError($"F10 failed: {ex}");
            }
        }

        private void KillEnemyTroops()
        {
            try
            {
                GameplayData data = Wave.Data;
                bool battle = data != null && data.Running && (data.CombatOn || data.SpawningEnemies || Wave.EnemiesAlive > 0);
                if (!battle)
                {
                    NineKingsPlugin.LogSource?.LogInfo("F11 ignored: not in battle.");
                    return;
                }

                Il2CppSystem.Collections.Generic.List<Troop> enemies = Wave.Enemies;
                if (enemies == null || enemies.Count == 0)
                {
                    NineKingsPlugin.LogSource?.LogInfo("F11 ignored: no enemies.");
                    return;
                }

                int count = enemies.Count;
                var batch = new Troop[count];
                for (int i = 0; i < count; i++)
                    batch[i] = enemies[i];

                int killed = 0;
                var hitColor = new Il2CppSystem.Nullable<HitEffectColor>(HitEffectColor.Enemies);
                for (int i = 0; i < batch.Length; i++)
                {
                    Troop troop = batch[i];
                    if (troop == null || troop.IsQueuedForDespawn || troop.CurrentHP <= 0d)
                        continue;

                    try
                    {
                        double hit = Math.Max(Math.Max(troop.CurrentHP, SafeMaxHp(troop)), 1d) * 10d;
                        troop.Damage(hit, false, 0f, 0L, troop, false, 0L, hitColor);
                        killed++;
                    }
                    catch (Exception ex)
                    {
                        troop.CurrentHP = 0d;
                        killed++;
                        NineKingsPlugin.LogSource?.LogWarning($"Damage failed for {troop.GetType().Name}, cleared health instead: {ex.Message}");
                    }
                }

                NineKingsPlugin.LogSource?.LogInfo($"F11 killed {killed} enemy troops.");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogError($"F11 failed: {ex}");
            }
        }

        private void Refresh()
        {
            try
            {
                LogPoliciesOnce();
                LogPolicyPools();
                GameplayData data = Wave.Data;
                if (data != null && data.Running)
                    CaptureInitialRoster(data);
                Render();
                DamageWindowHost.Sync(PanelVisible());
            }
            catch (Exception ex)
            {
                HeaderText = "Troop panel error";
                AllyCaption = ex.GetType().Name;
                EnemyCaption = ex.Message;
                AllyCells = Array.Empty<string>();
                EnemyCells = Array.Empty<string>();
                DamageWindowHost.Sync(PanelVisible());
                NineKingsPlugin.LogSource?.LogError($"Troop panel failed: {ex}");
            }
        }

        private void LogPoliciesOnce()
        {
            if (_policiesLogged)
                return;

            try
            {
                Policy[] policies = Policy.GetAll();
                if (policies == null || policies.Length == 0)
                    return;

                PolicyFilter.BindPolicyOptions(policies);

                var text = new StringBuilder();
                text.Append("Policies ");
                text.Append(policies.Length.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < policies.Length; i++)
                {
                    Policy policy = policies[i];
                    if (policy == null)
                        continue;

                    string description = null;
                    try
                    {
                        description = policy.GetDescription();
                    }
                    catch (Exception)
                    {
                    }

                    if (string.IsNullOrWhiteSpace(description))
                    {
                        try
                        {
                            description = policy.ItemDescriptionString;
                        }
                        catch (Exception)
                        {
                        }
                    }

                    text.Append('\n');
                    text.Append(PolicyFilter.ClassName(policy));
                    text.Append("  king ");
                    text.Append(policy.Owner.ToString());
                    text.Append(": ");
                    text.Append(description ?? "");
                }

                NineKingsPlugin.LogSource?.LogInfo(text.ToString());
                _policiesLogged = true;
            }
            catch (Exception ex)
            {
                if (_policiesWarned)
                    return;

                _policiesWarned = true;
                NineKingsPlugin.LogSource?.LogWarning($"Policy list is not ready yet: {ex.Message}");
            }
        }

        private void LogPolicyPools()
        {
            try
            {
                PolicyPoolSO[] pools = Resources.FindObjectsOfTypeAll<PolicyPoolSO>();
                if (pools == null)
                    return;

                for (int i = 0; i < pools.Length; i++)
                {
                    PolicyPoolSO pool = pools[i];
                    if (pool == null || !_loggedPools.Add(pool.Pointer))
                        continue;

                    Policy[] policies = pool.policies;
                    int count = policies == null ? 0 : policies.Length;
                    var text = new StringBuilder();
                    text.Append("PolicyPoolSO ");
                    text.Append(pool.name);
                    text.Append(" (");
                    text.Append(count.ToString(CultureInfo.InvariantCulture));
                    text.Append(')');
                    for (int p = 0; p < count; p++)
                    {
                        Policy policy = policies[p];
                        text.Append('\n');
                        text.Append(policy == null ? "null" : PolicyFilter.ClassName(policy));
                    }

                    NineKingsPlugin.LogSource?.LogInfo(text.ToString());
                }
            }
            catch (Exception ex)
            {
                if (_poolsWarned)
                    return;

                _poolsWarned = true;
                NineKingsPlugin.LogSource?.LogWarning($"Policy pools are not ready yet: {ex.Message}");
            }

            PolicyStoreSO[] stores = Resources.FindObjectsOfTypeAll<PolicyStoreSO>();

            for (int i = 0; stores != null && i < stores.Length; i++)
            {
                PolicyStoreSO store = stores[i];
                if (store == null || !_loggedPools.Add(store.Pointer))
                    continue;

                var text = new StringBuilder();
                text.Append("PolicyStoreSO ");
                text.Append(store.name);
                text.Append(" (");
                text.Append("default chaos chance = ");
                text.Append(store.DefaultChaosChance.ToString(CultureInfo.InvariantCulture));
                text.Append(", default special chance per policy = ");
                text.Append(store.DefaultSpecialChance.ToString(CultureInfo.InvariantCulture));
                text.Append(')');

                store.DefaultSpecialChance = BitConverter.Int32BitsToSingle(0x40555555);
                store.DefaultChaosChance = BitConverter.Int32BitsToSingle(0x402AAAAA);

                text = new StringBuilder();
                text.Append("PolicyStoreSO ");
                text.Append(store.name);
                text.Append(" changed to (");
                text.Append("default chaos chance = ");
                text.Append(store.DefaultChaosChance.ToString(CultureInfo.InvariantCulture));
                text.Append(", default special chance per policy = ");
                text.Append(store.DefaultSpecialChance.ToString(CultureInfo.InvariantCulture));
                text.Append(')');

                IntPtr fieldAddress = store.Pointer + 0x18;
                byte[] raw = new byte[8];
                Marshal.Copy(fieldAddress, raw, 0, raw.Length);
                text.Append(" bytes ");
                text.Append(fieldAddress.ToString("X"));
                text.Append(':');
                for (int b = 0; b < raw.Length; b++)
                {
                    text.Append(' ');
                    text.Append(raw[b].ToString("X2", CultureInfo.InvariantCulture));
                }

                NineKingsPlugin.LogSource?.LogInfo(text.ToString());
            }
        }

        private void CaptureInitialRoster(GameplayData data)
        {
            if (data.Wave != _snapWave)
            {
                _snapWave = data.Wave;
                _snapLocked = false;
                _bestUnits = 0;
                _lastSeenUnits = -1;
                _stableTicks = 0;
                _initialAllies = null;
                _initialEnemies = null;
                ClearExtraRows();
                AttackTickLog.Clear();
                DamageLedger.Clear();
                if (_archivedWave != data.Wave)
                {
                    _archivedWave = data.Wave;
                    ArchiveRound(data.Wave);
                }
            }

            if (_snapLocked)
                return;

            SideSummary allies = Summarize(Wave.Allies);
            SideSummary enemies = Summarize(Wave.Enemies);
            int units = allies.Units + enemies.Units;
            if (units != _lastSeenUnits)
            {
                _lastSeenUnits = units;
                _stableTicks = 0;
            }
            else
            {
                _stableTicks++;
            }

            if (enemies.Units > 0 && units >= _bestUnits)
            {
                _bestUnits = units;
                _initialAllies = allies;
                _initialEnemies = enemies;
            }

            bool spawning = data.SpawningEnemies || data.AreasSpawningAllies > 0;
            bool wasLocked = _snapLocked;
            if (!spawning && _bestUnits > 0 && (_stableTicks >= 3 || units < _bestUnits))
                _snapLocked = true;
            if (!wasLocked && _snapLocked)
                LogWaveEnemies();
        }

        private static string BepInExDirectory()
        {
            string plugins = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            return Path.GetDirectoryName(plugins);
        }

        private static string[] SnapshotPaths()
        {
            try
            {
                return new[]
                {
                    GameSnapshotFiles.DefaultSnapshotPath,
                    GameSnapshotFiles.BackupSnapshotPath
                };
            }
            catch (Exception)
            {
                string root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "AppData",
                    "LocalLow",
                    "SadSocket",
                    "9Kings");
                return new[]
                {
                    Path.Combine(root, "GameSnapshot.json"),
                    Path.Combine(root, "GameSnapshot.backup.json")
                };
            }
        }

        private static void ArchiveRound(int wave)
        {
            try
            {
                string directory = Path.Combine(
                    BepInExDirectory(),
                    "save_round_" + wave.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(directory);
                int copied = 0;
                string[] sources = SnapshotPaths();
                for (int i = 0; i < sources.Length; i++)
                {
                    string source = sources[i];
                    if (string.IsNullOrEmpty(source) || !File.Exists(source))
                        continue;

                    File.Copy(source, Path.Combine(directory, Path.GetFileName(source)), true);
                    copied++;
                }

                NineKingsPlugin.LogSource?.LogInfo($"Year {wave.ToString(CultureInfo.InvariantCulture)} save copied ({copied.ToString(CultureInfo.InvariantCulture)} files) to {directory}");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"Year {wave.ToString(CultureInfo.InvariantCulture)} save copy failed: {ex.Message}");
            }
        }

        private static void AddTroopsToPlots()
        {
            try
            {
                var troopAreas = KingdomAreaManager.GetAreasWithTroops();
                if (troopAreas == null || troopAreas.Count == 0)
                {
                    NineKingsPlugin.LogSource?.LogInfo("F7 add ignored: no KingdomArea has troops.");
                    return;
                }
                for (int i = 0; i < troopAreas.Count; i++)
                {
                    KingdomArea area = troopAreas[i];
                    if (area == null)
                        continue;

                    area.AddTroops(2);
                }

                NineKingsPlugin.LogSource?.LogInfo($"F7 added troops to {troopAreas.Count} areas.");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"F7 add troop failed: {ex.Message}");
            }
        }

        private static void AddAttackSpeedToPlots(double speedBoost = 1.1d)
        {
            try
            {
                var troopAreas = KingdomAreaManager.GetAreasWithTroops();
                if (troopAreas == null || troopAreas.Count == 0)
                {
                    NineKingsPlugin.LogSource?.LogInfo("RightAlt add ignored: no KingdomArea has troops.");
                    return;
                }
                for (int i = 0; i < troopAreas.Count; i++)
                {
                    KingdomArea area = troopAreas[i];
                    if (area == null)
                        continue;

                    area.AddAttackSpeed(speedBoost);
                }

                NineKingsPlugin.LogSource?.LogInfo($"RightAlt added {speedBoost.ToString(CultureInfo.InvariantCulture)} attack speed to {troopAreas.Count} areas.");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"RightAlt add attack speed failed: {ex.Message}");
            }
        }

        private static void RestoreLatestRound()
        {
            try
            {
                string root = BepInExDirectory();
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                {
                    NineKingsPlugin.LogSource?.LogWarning("F6 restore failed: BepInEx directory was not found.");
                    return;
                }

                string latest = null;
                string requested = NineKingsPlugin.RestoreRound?.Value?.Trim();
                if (!string.IsNullOrEmpty(requested))
                {
                    int wave;
                    if (!int.TryParse(requested, NumberStyles.Integer, CultureInfo.InvariantCulture, out wave))
                    {
                        NineKingsPlugin.LogSource?.LogWarning($"F6 restore failed: RestoreRound '{requested}' is not a year number.");
                        return;
                    }

                    latest = Path.Combine(root, "save_round_" + wave.ToString(CultureInfo.InvariantCulture));
                    if (!File.Exists(Path.Combine(latest, "GameSnapshot.json")))
                    {
                        NineKingsPlugin.LogSource?.LogWarning($"F6 restore failed: {latest} has no GameSnapshot.json.");
                        return;
                    }
                }
                else
                {
                    DateTime latestWrite = DateTime.MinValue;
                    string[] dirs = Directory.GetDirectories(root, "save_round_*");
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string marker = Path.Combine(dirs[i], "GameSnapshot.json");
                        if (!File.Exists(marker))
                            continue;

                        DateTime write = File.GetLastWriteTimeUtc(marker);
                        if (latest == null || write > latestWrite)
                        {
                            latest = dirs[i];
                            latestWrite = write;
                        }
                    }
                }

                if (latest == null)
                {
                    NineKingsPlugin.LogSource?.LogWarning("F6 restore failed: no save_round directory contains GameSnapshot.json.");
                    return;
                }

                string[] targets = SnapshotPaths();
                int copied = 0;
                for (int i = 0; i < targets.Length; i++)
                {
                    string target = targets[i];
                    if (string.IsNullOrEmpty(target))
                        continue;

                    string source = Path.Combine(latest, Path.GetFileName(target));
                    if (!File.Exists(source))
                        continue;

                    string parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);
                    File.Copy(source, target, true);
                    copied++;
                }

                NineKingsPlugin.LogSource?.LogInfo($"F6 restored {Path.GetFileName(latest)} over the current save ({copied.ToString(CultureInfo.InvariantCulture)} files).");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"F6 restore failed: {ex.Message}");
            }
        }

        private void LogWaveEnemies()
        {
            string king = "unknown";
            try
            {
                KingAffection waveKing = Wave.WaveKing;
                if (waveKing != null && !string.IsNullOrWhiteSpace(waveKing.Name))
                    king = waveKing.Name;
            }
            catch (Exception ex)
            {
                king = ex.GetType().Name;
            }

            string troops = _initialEnemies == null
                ? "Enemies  none"
                : FormatSide("Enemies", _initialEnemies, _initialEnemies);
            NineKingsPlugin.LogSource?.LogInfo($"Year {_snapWave} started. Enemy king: {king}\n{troops}");
        }

        internal static void CopyRoster(out string header, out string allyCaption, out string enemyCaption, out string[] allyCells, out string[] enemyCells)
        {
            header = HeaderText;
            allyCaption = AllyCaption;
            enemyCaption = EnemyCaption;
            allyCells = AllyCells;
            enemyCells = EnemyCells;
        }

        private void Render()
        {
            if (_initialAllies == null && _initialEnemies == null)
            {
                HeaderText = _paused ? "PAUSED    Space resumes" : "Waiting for a run.    Space pauses";
                AllyCaption = "Allies";
                EnemyCaption = "Enemies";
                AllyCells = Array.Empty<string>();
                EnemyCells = Array.Empty<string>();
                ClearExtraRows();
                return;
            }

            if (!DamageLedger.AcceptingUpdates())
                return;

            SideSummary liveAllies = Summarize(Wave.Allies);
            SideSummary liveEnemies = Summarize(Wave.Enemies);
            HeaderText = _paused
                ? $"Year {_snapWave}    PAUSED    Space resumes"
                : $"Year {_snapWave}    Space pauses    LeftAlt hides";
            AllyCaption = SideCaption("Allies", _initialAllies, liveAllies);
            EnemyCaption = SideCaption("Enemies", _initialEnemies, liveEnemies);
            AllyCells = RosterCells(_initialAllies, liveAllies, AllyExtras, AllyExtraOrder);
            EnemyCells = RosterCells(_initialEnemies, liveEnemies, EnemyExtras, EnemyExtraOrder);
        }

        private static string SideCaption(string title, SideSummary initial, SideSummary live)
        {
            return title
                + "  start x" + (initial == null ? 0 : initial.Units).ToString(CultureInfo.InvariantCulture)
                + "  alive x" + (live == null ? 0 : live.Units).ToString(CultureInfo.InvariantCulture)
                + "  hp " + FormatHp(live == null ? 0d : live.CurrentHp);
        }

        private static void ClearExtraRows()
        {
            AllyExtraOrder.Clear();
            EnemyExtraOrder.Clear();
            AllyExtras.Clear();
            EnemyExtras.Clear();
        }

        private static string[] RosterCells(SideSummary initial, SideSummary live, Dictionary<string, Row> remembered, List<string> order)
        {
            var liveByName = new Dictionary<string, Row>(StringComparer.Ordinal);
            if (live != null)
            {
                for (int i = 0; i < live.Rows.Length; i++)
                    liveByName[live.Rows[i].Name] = live.Rows[i];
            }

            var cells = new List<string>();
            if (initial != null)
            {
                for (int i = 0; i < initial.Rows.Length; i++)
                {
                    Row row = initial.Rows[i];
                    liveByName.TryGetValue(row.Name, out Row alive);
                    AppendCells(cells, row, alive);
                    liveByName.Remove(row.Name);
                }
            }

            foreach (Row extra in liveByName.Values)
            {
                if (!remembered.ContainsKey(extra.Name))
                    order.Add(extra.Name);
                remembered[extra.Name] = extra;
            }

            for (int i = 0; i < order.Count; i++)
            {
                Row row = remembered[order[i]];
                if (!liveByName.ContainsKey(row.Name))
                {
                    row.Count = 0;
                    row.CurrentHp = 0d;
                }

                AppendCells(cells, null, row);
            }

            return cells.ToArray();
        }

        private static void AppendCells(List<string> cells, Row initial, Row alive)
        {
            Row named = initial ?? alive;
            double samples = Math.Max(named.Samples, 1);
            var name = new StringBuilder(named.Name);
            if (named.IsRanged)
                name.Append(" (ranged, ").Append(named.Range.ToString(CultureInfo.InvariantCulture)).Append("m)");
            if (named.ProjectileBased)
                name.Append(" (projectile, ").Append(named.ProjectileSize.ToString(CultureInfo.InvariantCulture)).Append("m)");
            cells.Add(name.ToString());
            cells.Add((initial == null ? 0 : initial.Count).ToString(CultureInfo.InvariantCulture));
            cells.Add((alive == null ? 0 : alive.Count).ToString(CultureInfo.InvariantCulture));
            cells.Add(FormatHp(initial == null ? 0d : initial.MaxHp / Math.Max(initial.Samples, 1)));
            cells.Add(FormatHp(alive == null ? 0d : alive.CurrentHp / samples));
            cells.Add(FormatStat(named.Attack / samples));
            cells.Add(FormatStat(named.Speed / samples));
            Row hits = alive != null && alive.HitSamples > 0 ? alive : named;
            cells.Add(hits.HitSamples == 0 ? "-" : FormatStat(hits.Hits / (double)hits.HitSamples));
            cells.Add(hits.HitSamples == 0 ? "-" : FormatHp(hits.Dealt / hits.HitSamples));
            cells.Add(FormatStat(named.Move / samples));
            Row received = alive != null && alive.Samples > 0 ? alive : named;
            cells.Add(FormatReceived(received.Received));
        }

        private static SideSummary Summarize(Il2CppSystem.Collections.Generic.List<Troop> troops)
        {
            var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
            var summary = new SideSummary();
            if (troops == null)
            {
                summary.Rows = Array.Empty<Row>();
                return summary;
            }

            int count = troops.Count;
            for (int i = 0; i < count; i++)
            {
                Troop troop = troops[i];
                if (troop == null || troop.IsQueuedForDespawn || troop.CurrentHP <= 0d)
                    continue;
                if (troop.Type != EntityType.Battler)
                    continue;

                string key = TroopLabel(troop);
                RememberLabel(troop.Pointer, key);
                if (!rows.TryGetValue(key, out Row row))
                {
                    // first time we see this troop
                    row = new Row { Name = key };
                    rows.Add(key, row);

                    // get the EntityData
                    EntitySo data = troop._config;
                    if (data != null)
                    {
                        row.Received = SafeReceived(troop);
                        row.IsRanged = data.IsRanged;
                        row.Range = row.IsRanged ? data.AttackRange : 0f;
                        row.ProjectileBased = data.ProjectileBased;
                        row.ProjectileSize = row.ProjectileBased ? data.ProjectileSize : -1.0f;                        
                    }
                }

                int bodies = troop.clusterSize > 1 ? troop.clusterSize : 1;
                double maxHp = SafeMaxHp(troop);
                row.Count += bodies;
                row.Samples++;
                row.Attack += SafeStat(troop.GetAttackStrength);
                row.Speed += SafeStat(troop.GetAttackSpeed);
                if (AttackTickLog.TryGet(troop, out int hits, out double dealt))
                {
                    row.Hits += hits;
                    row.Dealt += dealt;
                    row.HitSamples++;
                }
                row.Move += SafeStat(troop.GetMoveSpeed);
                row.CurrentHp += troop.CurrentHP;
                row.MaxHp += maxHp;
                summary.Units += bodies;
                summary.CurrentHp += troop.CurrentHP;
                summary.MaxHp += maxHp;
            }

            var sorted = new List<Row>(rows.Values);
            sorted.Sort(static (a, b) =>
            {
                int byCount = b.Count.CompareTo(a.Count);
                return byCount != 0 ? byCount : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            });
            summary.Rows = sorted.ToArray();
            summary.Count = summary.Rows.Length;
            return summary;
        }

        private static double SafeStat(Func<double> read)
        {
            try
            {
                return read();
            }
            catch (Exception)
            {
                return 0d;
            }
        }

        private static double SafeMaxHp(Troop troop)
        {
            try
            {
                double maxHp = troop.GetMaxHP();
                if (maxHp > 0d)
                    return maxHp;
            }
            catch (Exception)
            {
            }

            return Math.Max(troop.CurrentHP, 0d);
        }

        internal static string TroopName(Troop troop)
        {
            IntPtr klass = IL2CPP.il2cpp_object_get_class(troop.Pointer);
            string name = IL2CPP.il2cpp_class_get_name_(klass);
            return string.IsNullOrEmpty(name) ? "Troop" : name;
        }


        private static bool PanelVisible()
        {
            return NineKingsPlugin.ShowPanel == null || NineKingsPlugin.ShowPanel.Value;
        }

        internal static void ClearLabels()
        {
            lock (LabelGate)
                Labels.Clear();
        }

        internal static void RememberLabel(IntPtr pointer, string label)
        {
            if (pointer == IntPtr.Zero || string.IsNullOrEmpty(label))
                return;
            lock (LabelGate)
                Labels[pointer] = label;
        }

        internal static bool TryCachedLabel(IntPtr pointer, out string label)
        {
            lock (LabelGate)
                return Labels.TryGetValue(pointer, out label);
        }

        internal static string TroopLabel(Troop troop)
        {
            string name = null;
            try
            {
                CardSo card = troop.CardScriptable;
                if (card != null)
                {
                    name = FirstText(card.ItemName, card.ItemNameString);
                }
            }
            catch (Exception)
            {
            }

            if (string.IsNullOrWhiteSpace(name))
                name = TroopName(troop);

            if (name.StartsWith("Troop_", StringComparison.Ordinal))
                name = name.Substring("Troop_".Length);

            string range = troop.Range switch
            {
                EntityRange.Range => "ranged",
                EntityRange.NotPriority => "other",
                _ => "melee"
            };
            return name + " (" + range + ")";
        }

        private static string FirstText(string preferred, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(preferred))
                return preferred;
            return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
        }

        private static string FormatSide(string title, SideSummary initial, SideSummary live)
        {
            var text = new StringBuilder();
            var liveByName = new Dictionary<string, Row>(StringComparer.Ordinal);
            if (live != null)
            {
                for (int i = 0; i < live.Rows.Length; i++)
                    liveByName[live.Rows[i].Name] = live.Rows[i];
            }

            text.Append(title);
            text.Append("  start x");
            text.Append((initial == null ? 0 : initial.Units).ToString(CultureInfo.InvariantCulture));
            text.Append("  alive x");
            text.Append((live == null ? 0 : live.Units).ToString(CultureInfo.InvariantCulture));
            text.Append("  hp ");
            text.Append(FormatHp(live == null ? 0d : live.CurrentHp));
            text.Append('\n');

            if (initial == null || initial.Rows.Length == 0)
            {
                text.Append("none");
                return text.ToString();
            }

            for (int i = 0; i < initial.Rows.Length; i++)
            {
                Row row = initial.Rows[i];
                liveByName.TryGetValue(row.Name, out Row alive);
                AppendRow(text, row, alive);
                liveByName.Remove(row.Name);
            }

            foreach (Row extra in liveByName.Values)
                AppendRow(text, null, extra);

            return text.ToString();
        }

        private static void AppendRow(StringBuilder text, Row initial, Row alive)
        {
            Row named = initial ?? alive;
            double samples = Math.Max(named.Samples, 1);
            text.Append(named.Name);
            if (named.IsRanged)
                text.Append(" (ranged, " + named.Range + "m)");
            if (named.ProjectileBased)
                text.Append(" (projectile, " + named.ProjectileSize + "m)");
            text.Append("  x");
            text.Append((initial == null ? 0 : initial.Count).ToString(CultureInfo.InvariantCulture));
            text.Append("  atk ");
            text.Append(FormatStat(named.Attack / samples));
            text.Append("  spd ");
            text.Append(FormatStat(named.Speed / samples));
            text.Append("  hits ");
            Row hits = alive != null && alive.HitSamples > 0 ? alive : named;
            text.Append(hits.HitSamples == 0 ? "-" : FormatStat(hits.Hits / hits.HitSamples));
            text.Append("  dmg ");
            text.Append(hits.HitSamples == 0 ? "-" : FormatHp(hits.Dealt / hits.HitSamples));
            text.Append("  mov ");
            text.Append(FormatStat(named.Move / samples));
            text.Append("  alive x");
            text.Append((alive == null ? 0 : alive.Count).ToString(CultureInfo.InvariantCulture));
            text.Append("  avghp_init ");
            text.Append(FormatHp(initial == null ? 0d : initial.MaxHp / Math.Max(initial.Samples, 1)));
            text.Append("  avghp ");
            text.Append(FormatHp(alive == null ? 0d : alive.CurrentHp / samples));
            text.Append("  recv ");
            Row received = alive != null && alive.Samples > 0 ? alive : named;
            text.Append(FormatReceived(received.Received));
            text.Append('\n');
        }

        private static double SafeReceived(Troop troop)
        {
            try
            {
                EntityData data = troop.PlayData;
                if (data == null)
                    return 0d;
                return data.receivedDamageMultiplier;
            }
            catch (Exception)
            {
                return 0d;
            }
        }

        private static string FormatStat(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string FormatReceived(double value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static string FormatHp(double value)
        {
            double rounded = Math.Round(value);
            return rounded.ToString("N0", CultureInfo.InvariantCulture);
        }

        private sealed class Row
        {
            public string Name;
            public int Count;
            public int Samples;
            public double Attack;
            public double Speed;
            public double Hits;
            public double Dealt;
            public int HitSamples;
            public double Move;
            public double CurrentHp;
            public double MaxHp;
            public double Received;
            public bool IsRanged;
            public float Range;
            public bool ProjectileBased;
            public float ProjectileSize;
        }

        private sealed class SideSummary
        {
            public Row[] Rows = Array.Empty<Row>();
            public int Count;
            public int Units;
            public double CurrentHp;
            public double MaxHp;
        }
    }
}
