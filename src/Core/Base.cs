using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

namespace ShopDesk.Core
{
    public static class AppInfo
    {
        /// <summary>The name people see: window title, top bar, shortcuts.</summary>
        public const string Name = "Kannan Stores Print Desk App";
    }

    /// <summary>Where everything lives on disk.</summary>
    public static class Paths
    {
        public static readonly string DataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ShopDesk");
        public static string DbFile => Path.Combine(DataRoot, "shopdesk.db");
        public static string Archive => Path.Combine(DataRoot, "Archive");
        public static string Scans => Path.Combine(DataRoot, "Scans");
        public static string Logs => Path.Combine(DataRoot, "Logs");
        public static readonly string Temp = Path.Combine(Path.GetTempPath(), "ShopDesk");
        public static readonly string User = Environment.UserName;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out string path);
        private static readonly Guid DownloadsFolder = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        private static string _downloads;
        public static string Downloads
        {
            get
            {
                if (_downloads != null) return _downloads;
                try
                {
                    if (SHGetKnownFolderPath(DownloadsFolder, 0, IntPtr.Zero, out var p) == 0 && Directory.Exists(p))
                        return _downloads = p;
                }
                catch { }
                return _downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }

        public static void Ensure()
        {
            foreach (var d in new[] { DataRoot, Archive, Scans, Logs, Temp })
                Directory.CreateDirectory(d);
        }

        public static string DayFolder(string root, DateTime day)
        {
            var d = Path.Combine(root, day.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>A file name in dir that doesn't clash with an existing file.</summary>
        public static string Unique(string dir, string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            var p = Path.Combine(dir, fileName);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, $"{name} ({i}){ext}");
            return p;
        }
    }

    public static class Log
    {
        private static readonly object Gate = new object();
        public static void Info(string msg) => Write("INFO", msg);
        public static void Error(string msg, Exception ex = null) => Write("ERROR", ex == null ? msg : $"{msg}: {ex}");
        private static void Write(string level, string msg)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Paths.Logs);
                    File.AppendAllText(Path.Combine(Paths.Logs, DateTime.Now.ToString("yyyy-MM-dd") + ".log"),
                        $"{DateTime.Now:HH:mm:ss} [{level}] [{Paths.User}] {msg}{Environment.NewLine}");
                }
            }
            catch { }
        }
    }

    /// <summary>Small helper around SQLite. One shared database for every Windows account on the laptop.</summary>
    public static class Db
    {
        public const string TimeFmt = "yyyy-MM-dd HH:mm:ss";
        public const string DayFmt = "yyyy-MM-dd";

        private static string ConnString => new SqliteConnectionStringBuilder
        {
            DataSource = Paths.DbFile,
            DefaultTimeout = 15,
            Pooling = true
        }.ToString();

        public static SqliteConnection Open()
        {
            var c = new SqliteConnection(ConnString);
            c.Open();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "PRAGMA busy_timeout=8000;";
                cmd.ExecuteNonQuery();
            }
            return c;
        }

        public static void Init()
        {
            using var c = Open();
            Exec(c, "PRAGMA journal_mode=WAL;");
            Exec(c, @"
CREATE TABLE IF NOT EXISTS files(
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  owner TEXT NOT NULL,
  path TEXT NOT NULL,
  name TEXT NOT NULL,
  source TEXT NOT NULL,
  size INTEGER NOT NULL DEFAULT 0,
  mtime TEXT,
  added_at TEXT NOT NULL,
  status TEXT NOT NULL DEFAULT 'new',
  print_count INTEGER NOT NULL DEFAULT 0,
  printed_at TEXT,
  pages INTEGER,
  archived_at TEXT,
  deleted_at TEXT,
  missing INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS ix_files_owner ON files(owner, archived_at, deleted_at);
CREATE TABLE IF NOT EXISTS jobs(
  id TEXT PRIMARY KEY,
  ts TEXT NOT NULL,
  day TEXT NOT NULL,
  kind TEXT NOT NULL,
  item TEXT NOT NULL,
  file_id INTEGER,
  color INTEGER NOT NULL DEFAULT 0,
  pages INTEGER NOT NULL DEFAULT 0,
  copies INTEGER NOT NULL DEFAULT 1,
  units REAL NOT NULL DEFAULT 0,
  rate REAL NOT NULL DEFAULT 0,
  amount REAL NOT NULL,
  list_amount REAL NOT NULL,
  override_reason TEXT,
  voided INTEGER NOT NULL DEFAULT 0,
  void_reason TEXT,
  voided_at TEXT,
  user TEXT,
  synced INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS ix_jobs_day ON jobs(day);
CREATE TABLE IF NOT EXISTS closings(
  day TEXT PRIMARY KEY,
  ts TEXT,
  expected REAL,
  cash REAL,
  upi REAL,
  note TEXT,
  user TEXT,
  synced INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT);
");
        }

        public static int Exec(SqliteConnection c, string sql, params (string, object)[] args)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
            return cmd.ExecuteNonQuery();
        }

        public static int Exec(string sql, params (string, object)[] args)
        {
            using var c = Open();
            return Exec(c, sql, args);
        }

        /// <summary>Runs an INSERT and returns the new row id on the same connection.</summary>
        public static long Insert(string sql, params (string, object)[] args)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql + "; SELECT last_insert_rowid();";
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public static object Scalar(string sql, params (string, object)[] args)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
            var r = cmd.ExecuteScalar();
            return r == DBNull.Value ? null : r;
        }

        public static List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object)[] args)
        {
            var list = new List<T>();
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(map(r));
            return list;
        }

        public static string Now() => DateTime.Now.ToString(TimeFmt, CultureInfo.InvariantCulture);
        public static string Day(DateTime d) => d.ToString(DayFmt, CultureInfo.InvariantCulture);
        public static DateTime ParseTime(string s) =>
            DateTime.TryParseExact(s, TimeFmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;

        public static string Str(SqliteDataReader r, string col) { var i = r.GetOrdinal(col); return r.IsDBNull(i) ? null : r.GetString(i); }
        public static long Long(SqliteDataReader r, string col) { var i = r.GetOrdinal(col); return r.IsDBNull(i) ? 0 : r.GetInt64(i); }
        public static double Dbl(SqliteDataReader r, string col) { var i = r.GetOrdinal(col); return r.IsDBNull(i) ? 0 : r.GetDouble(i); }
    }

    /// <summary>Key/value settings stored in the shared database, with defaults.</summary>
    public static class Settings
    {
        private static readonly Dictionary<string, string> Defaults = new Dictionary<string, string>
        {
            ["rate.print.bw"] = "2",
            ["rate.print.color"] = "10",
            ["rate.xerox.bw"] = "2",
            ["rate.xerox.color"] = "10",
            ["rate.idcopy.bw"] = "5",
            ["rate.idcopy.color"] = "15",
            ["rate.scan"] = "10",
            ["min.charge"] = "0",
            ["duplex.billing"] = "side",
            ["quick.items"] = "ലാമിനേഷൻ = 20\nഓൺലൈൻ സേവനം = 50\nടൈപ്പിംഗ് (ഒരു പേജ്) = 30\nഫോട്ടോ പ്രിന്റ് = 10",
            ["upload.presets"] = "ഫോട്ടോ | 50 | 600 | jpg\nഒപ്പ് (Signature) | 30 | 400 | jpg\nഡോക്യുമെന്റ് JPG | 300 | 1800 | jpg\nഡോക്യുമെന്റ് PDF | 200 | 1700 | pdf\nഡോക്യുമെന്റ് PDF (വലുത്) | 500 | 2000 | pdf",
            ["archive.hours"] = "2",
            ["retention.days"] = "15",
            ["ink.black.cap"] = "4500",
            ["ink.color.cap"] = "7500",
            ["ink.black.used"] = "0",
            ["ink.color.used"] = "0",
            ["duplex.reverse"] = "0",
            ["scan.dpi"] = "200",
            ["sync.url"] = "",
            ["help.phone"] = "",
            ["shop.name"] = AppInfo.Name,
        };

        private static readonly object Gate = new object();
        private static Dictionary<string, string> _cache;

        private static Dictionary<string, string> Cache
        {
            get
            {
                lock (Gate)
                {
                    if (_cache == null)
                    {
                        _cache = new Dictionary<string, string>();
                        foreach (var (k, v) in Db.Query("SELECT key, value FROM settings", r => (r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1))))
                            _cache[k] = v;
                    }
                    return _cache;
                }
            }
        }

        public static void Reload() { lock (Gate) _cache = null; }

        public static string Get(string key)
        {
            var c = Cache;
            lock (Gate)
            {
                if (c.TryGetValue(key, out var v)) return v;
                return Defaults.TryGetValue(key, out var d) ? d : "";
            }
        }

        public static void Set(string key, string value)
        {
            Db.Exec("INSERT INTO settings(key, value) VALUES(@k, @v) ON CONFLICT(key) DO UPDATE SET value=@v",
                ("@k", key), ("@v", value ?? ""));
            var c = Cache;
            lock (Gate) c[key] = value ?? "";
        }

        public static double GetDouble(string key, double fallback = 0) =>
            double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        public static int GetInt(string key, int fallback = 0) =>
            int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;

        public static bool GetBool(string key) => Get(key) == "1";

        public static void SetDouble(string key, double v) => Set(key, v.ToString("0.####", CultureInfo.InvariantCulture));

        /// <summary>Adds to a numeric setting atomically (used for ink counters shared by both accounts).</summary>
        public static void Add(string key, double delta)
        {
            lock (Gate)
            {
                using var c = Db.Open();
                using var tx = c.BeginTransaction();
                double cur = 0;
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT value FROM settings WHERE key=@k";
                    cmd.Parameters.AddWithValue("@k", key);
                    var r = cmd.ExecuteScalar();
                    if (r is string s) double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out cur);
                }
                var next = (cur + delta).ToString("0.####", CultureInfo.InvariantCulture);
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO settings(key, value) VALUES(@k, @v) ON CONFLICT(key) DO UPDATE SET value=@v";
                    cmd.Parameters.AddWithValue("@k", key);
                    cmd.Parameters.AddWithValue("@v", next);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
                _cache = null;
            }
        }

        public static bool CheckPin(string pin)
        {
            var stored = Get("pin.hash");
            if (string.IsNullOrEmpty(stored)) return pin == "1234";
            return stored == Hash(pin);
        }

        public static void SetPin(string pin) => Set("pin.hash", Hash(pin));

        private static string Hash(string pin)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var b = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("shopdesk:" + pin));
            return Convert.ToHexString(b);
        }
    }

    public static class Fmt
    {
        private static readonly CultureInfo In = CultureInfo.GetCultureInfo("en-IN");
        public static string Money(double v) =>
            "₹" + (Math.Abs(v - Math.Round(v)) < 0.005 ? Math.Round(v).ToString("#,##0", In) : v.ToString("#,##0.00", In));

        public static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "ഇപ്പോൾ";
            if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} മിനിറ്റ് മുമ്പ്";
            if (d.TotalHours < 12 && t.Date == DateTime.Today) return $"{(int)d.TotalHours} മണിക്കൂർ മുമ്പ്";
            if (t.Date == DateTime.Today) return t.ToString("h:mm tt", In);
            if (t.Date == DateTime.Today.AddDays(-1)) return "ഇന്നലെ " + t.ToString("h:mm tt", In);
            return t.ToString("d MMM, h:mm tt", In);
        }

        public static string Bytes(long b) =>
            b >= 1024L * 1024 * 1024 ? $"{b / 1024.0 / 1024 / 1024:0.0} GB" :
            b >= 1024 * 1024 ? $"{b / 1024.0 / 1024:0.0} MB" : $"{Math.Max(1, b / 1024)} KB";

        public static double ParseMoney(string s)
        {
            s = (s ?? "").Replace("₹", "").Replace(",", "").Trim();
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN;
        }
    }
}
