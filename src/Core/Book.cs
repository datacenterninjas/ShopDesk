using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ShopDesk.Core
{
    public class Quote
    {
        public double Units;
        public double Rate;
        public double Amount;
        public string Describe() => $"{Units:0.##} × {Fmt.Money(Rate)}";
    }

    /// <summary>Prices come from the rate card. Each day book entry stores the rate it was charged at.</summary>
    public static class Pricing
    {
        public static double Rate(string kind, bool color) => kind switch
        {
            "print" => Settings.GetDouble(color ? "rate.print.color" : "rate.print.bw"),
            "xerox" => Settings.GetDouble(color ? "rate.xerox.color" : "rate.xerox.bw"),
            "idcopy" => Settings.GetDouble(color ? "rate.idcopy.color" : "rate.idcopy.bw"),
            "scan" => Settings.GetDouble("rate.scan"),
            _ => 0
        };

        /// <param name="pages">pages per copy</param>
        public static Quote For(string kind, bool color, int pages, int copies, bool twoSided)
        {
            double units;
            if (kind == "idcopy") units = copies;
            else if (twoSided && Settings.Get("duplex.billing") == "sheet") units = Math.Ceiling(pages / 2.0) * copies;
            else units = (double)pages * copies;
            var rate = Rate(kind, color);
            var amount = Math.Round(units * rate, 2);
            var min = Settings.GetDouble("min.charge");
            if (units > 0 && min > 0 && amount < min) amount = min;
            return new Quote { Units = units, Rate = rate, Amount = amount };
        }

        public static List<(string name, double price)> QuickItems()
        {
            var list = new List<(string, double)>();
            foreach (var line in Settings.Get("quick.items").Split('\n'))
            {
                var i = line.LastIndexOf('=');
                if (i <= 0) continue;
                var name = line.Substring(0, i).Trim();
                if (name.Length == 0) continue;
                if (double.TryParse(line.Substring(i + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                    list.Add((name, p));
            }
            return list;
        }
    }

    public class JobEntry
    {
        public string Id, Ts, Day, Kind, Item, OverrideReason, VoidReason, User;
        public long? FileId;
        public bool Color, Voided;
        public int Pages, Copies;
        public double Units, Rate, Amount, ListAmount;
        public DateTime Time => Db.ParseTime(Ts);
    }

    public static class Book
    {
        public static readonly Dictionary<string, string> KindNames = new Dictionary<string, string>
        {
            ["print"] = "പ്രിന്റ്",
            ["xerox"] = "സീറോക്സ്",
            ["idcopy"] = "ഐഡി കാർഡ് കോപ്പി",
            ["scan"] = "സ്കാൻ",
            ["extra"] = "മറ്റു ജോലികൾ",
        };

        public static event Action Changed;

        public static string Add(string kind, string item, double amount, double listAmount, double units = 0, double rate = 0,
            bool color = false, int pages = 0, int copies = 1, long? fileId = null, string overrideReason = null)
        {
            var id = Guid.NewGuid().ToString("N");
            var now = DateTime.Now;
            Db.Exec(@"INSERT INTO jobs(id, ts, day, kind, item, file_id, color, pages, copies, units, rate, amount, list_amount, override_reason, user)
                      VALUES(@id, @ts, @day, @kind, @item, @file, @color, @pages, @copies, @units, @rate, @amount, @list, @ovr, @user)",
                ("@id", id), ("@ts", now.ToString(Db.TimeFmt, CultureInfo.InvariantCulture)), ("@day", Db.Day(now)),
                ("@kind", kind), ("@item", item), ("@file", fileId), ("@color", color ? 1 : 0), ("@pages", pages),
                ("@copies", copies), ("@units", units), ("@rate", rate), ("@amount", amount), ("@list", listAmount),
                ("@ovr", overrideReason), ("@user", Paths.User));
            Log.Info($"Book: {kind} '{item}' {amount}");
            Changed?.Invoke();
            return id;
        }

        public static void Void(string id, string reason)
        {
            Db.Exec("UPDATE jobs SET voided=1, void_reason=@r, voided_at=@t, synced=0 WHERE id=@id",
                ("@r", reason), ("@t", Db.Now()), ("@id", id));
            Log.Info($"Book: voided {id} ({reason})");
            Changed?.Invoke();
        }

        private static JobEntry Map(Microsoft.Data.Sqlite.SqliteDataReader r) => new JobEntry
        {
            Id = Db.Str(r, "id"), Ts = Db.Str(r, "ts"), Day = Db.Str(r, "day"), Kind = Db.Str(r, "kind"), Item = Db.Str(r, "item"),
            FileId = r.IsDBNull(r.GetOrdinal("file_id")) ? (long?)null : Db.Long(r, "file_id"),
            Color = Db.Long(r, "color") == 1, Pages = (int)Db.Long(r, "pages"), Copies = (int)Db.Long(r, "copies"),
            Units = Db.Dbl(r, "units"), Rate = Db.Dbl(r, "rate"), Amount = Db.Dbl(r, "amount"), ListAmount = Db.Dbl(r, "list_amount"),
            OverrideReason = Db.Str(r, "override_reason"), Voided = Db.Long(r, "voided") == 1, VoidReason = Db.Str(r, "void_reason"),
            User = Db.Str(r, "user")
        };

        public static List<JobEntry> Entries(DateTime day) =>
            Db.Query("SELECT * FROM jobs WHERE day=@d ORDER BY ts DESC", Map, ("@d", Db.Day(day)));

        public static List<JobEntry> Unsynced() =>
            Db.Query("SELECT * FROM jobs WHERE synced=0 ORDER BY ts LIMIT 500", Map);

        public static void MarkSynced(IEnumerable<string> ids)
        {
            using var c = Db.Open();
            using var tx = c.BeginTransaction();
            foreach (var id in ids)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE jobs SET synced=1 WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        public static double Total(DateTime from, DateTime toInclusive) =>
            Convert.ToDouble(Db.Scalar("SELECT COALESCE(SUM(amount),0) FROM jobs WHERE voided=0 AND day>=@a AND day<=@b",
                ("@a", Db.Day(from)), ("@b", Db.Day(toInclusive))) ?? 0.0, CultureInfo.InvariantCulture);

        public static Dictionary<string, double> ByDay(DateTime from, DateTime toInclusive)
        {
            var d = new Dictionary<string, double>();
            foreach (var (day, amt) in Db.Query("SELECT day, SUM(amount) FROM jobs WHERE voided=0 AND day>=@a AND day<=@b GROUP BY day",
                         r => (r.GetString(0), r.GetDouble(1)), ("@a", Db.Day(from)), ("@b", Db.Day(toInclusive))))
                d[day] = amt;
            return d;
        }

        public static List<(string kind, double amount, int count)> ByKind(DateTime from, DateTime toInclusive) =>
            Db.Query("SELECT kind, SUM(amount), COUNT(*) FROM jobs WHERE voided=0 AND day>=@a AND day<=@b GROUP BY kind ORDER BY SUM(amount) DESC",
                r => (r.GetString(0), r.GetDouble(1), r.GetInt32(2)), ("@a", Db.Day(from)), ("@b", Db.Day(toInclusive)));

        public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        public static DateTime MonthStart(DateTime d) => new DateTime(d.Year, d.Month, 1);

        public static (double cash, double upi, string ts)? Closing(DateTime day)
        {
            var rows = Db.Query("SELECT cash, upi, ts FROM closings WHERE day=@d", r => (Db.Dbl(r, "cash"), Db.Dbl(r, "upi"), Db.Str(r, "ts")), ("@d", Db.Day(day)));
            return rows.Count == 0 ? null : rows[0];
        }

        public static void SaveClosing(DateTime day, double expected, double cash, double upi)
        {
            Db.Exec(@"INSERT INTO closings(day, ts, expected, cash, upi, user, synced) VALUES(@d, @t, @e, @c, @u, @usr, 0)
                      ON CONFLICT(day) DO UPDATE SET ts=@t, expected=@e, cash=@c, upi=@u, user=@usr, synced=0",
                ("@d", Db.Day(day)), ("@t", Db.Now()), ("@e", expected), ("@c", cash), ("@u", upi), ("@usr", Paths.User));
            Log.Info($"Closing {Db.Day(day)}: expected {expected}, cash {cash}, upi {upi}");
            Changed?.Invoke();
        }

        public static List<(string day, double expected, double cash, double upi)> UnsyncedClosings() =>
            Db.Query("SELECT day, expected, cash, upi FROM closings WHERE synced=0", r => (r.GetString(0), Db.Dbl(r, "expected"), Db.Dbl(r, "cash"), Db.Dbl(r, "upi")));

        public static void MarkClosingsSynced(IEnumerable<string> days)
        {
            foreach (var d in days) Db.Exec("UPDATE closings SET synced=1 WHERE day=@d", ("@d", d));
        }
    }
}
