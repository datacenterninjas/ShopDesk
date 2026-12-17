using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ShopDesk.Core
{
    public class FileItem
    {
        public long Id;
        public string Owner, Path, Name, Source, Status, AddedAt, PrintedAt, ArchivedAt;
        public long Size;
        public int PrintCount;
        public int? Pages;
        public bool Missing;

        public DateTime Added => Db.ParseTime(AddedAt);
        public bool Archived => !string.IsNullOrEmpty(ArchivedAt);
        public bool Printed => Status == "printed";
        public string Ext => System.IO.Path.GetExtension(Name).ToLowerInvariant();
        public bool IsImage => FileTypes.Images.Contains(Ext);
        public bool IsPdf => Ext == ".pdf";
        public bool IsOffice => FileTypes.Office.Contains(Ext);
    }

    public static class FileTypes
    {
        public static readonly HashSet<string> Images = new HashSet<string> { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".jfif" };
        public static readonly HashSet<string> Office = new HashSet<string> { ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".rtf", ".txt" };
        public static bool Printable(string path)
        {
            var e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".pdf" || Images.Contains(e) || Office.Contains(e);
        }
    }

    public static class FileStore
    {
        public static event Action Changed;
        public static void RaiseChanged() => Changed?.Invoke();

        private static FileItem Map(Microsoft.Data.Sqlite.SqliteDataReader r) => new FileItem
        {
            Id = Db.Long(r, "id"), Owner = Db.Str(r, "owner"), Path = Db.Str(r, "path"), Name = Db.Str(r, "name"),
            Source = Db.Str(r, "source"), Status = Db.Str(r, "status"), AddedAt = Db.Str(r, "added_at"),
            PrintedAt = Db.Str(r, "printed_at"), ArchivedAt = Db.Str(r, "archived_at"), Size = Db.Long(r, "size"),
            PrintCount = (int)Db.Long(r, "print_count"),
            Pages = r.IsDBNull(r.GetOrdinal("pages")) ? (int?)null : (int)Db.Long(r, "pages"),
            Missing = Db.Long(r, "missing") == 1
        };

        public static FileItem Get(long id) =>
            Db.Query("SELECT * FROM files WHERE id=@id", Map, ("@id", id)).FirstOrDefault();

        /// <summary>Today's list: everything added today (even if already moved to the archive), plus this account's files still in Downloads.</summary>
        public static List<FileItem> Today() =>
            Db.Query(@"SELECT * FROM files WHERE deleted_at IS NULL AND missing=0
                         AND (owner=@o OR source<>'download')
                         AND (archived_at IS NULL OR added_at>=@d)
                       ORDER BY added_at DESC", Map, ("@o", Paths.User), ("@d", Db.Day(DateTime.Today)));

        /// <summary>Earlier files: archived files from previous days, newest first.</summary>
        public static List<FileItem> Earlier(int limit = 400) =>
            Db.Query(@"SELECT * FROM files WHERE deleted_at IS NULL AND missing=0 AND archived_at IS NOT NULL AND added_at<@d
                       ORDER BY added_at DESC LIMIT @n", Map, ("@d", Db.Day(DateTime.Today)), ("@n", limit));

        public static int NewCount() =>
            Convert.ToInt32(Db.Scalar(@"SELECT COUNT(*) FROM files WHERE deleted_at IS NULL AND missing=0 AND status='new'
                AND (owner=@o OR source<>'download') AND (archived_at IS NULL OR added_at>=@d)",
                ("@o", Paths.User), ("@d", Db.Day(DateTime.Today))) ?? 0);

        public static long Register(string path, string source, bool archivedLocation)
        {
            var fi = new FileInfo(path);
            var id = Db.Insert(@"INSERT INTO files(owner, path, name, source, size, mtime, added_at, archived_at)
                      VALUES(@o, @p, @n, @s, @sz, @mt, @a, @arch)",
                ("@o", Paths.User), ("@p", path), ("@n", fi.Name), ("@s", source), ("@sz", fi.Exists ? fi.Length : 0),
                ("@mt", fi.Exists ? fi.LastWriteTime.ToString(Db.TimeFmt, CultureInfo.InvariantCulture) : null),
                ("@a", Db.Now()), ("@arch", archivedLocation ? Db.Now() : null));
            Log.Info($"File added ({source}): {path}");
            Changed?.Invoke();
            return id;
        }

        public static void MarkPrinted(long id)
        {
            Db.Exec("UPDATE files SET status='printed', print_count=print_count+1, printed_at=@t WHERE id=@id", ("@t", Db.Now()), ("@id", id));
            Changed?.Invoke();
        }

        public static void SetPages(long id, int pages) => Db.Exec("UPDATE files SET pages=@p WHERE id=@id", ("@p", pages), ("@id", id));

        public static bool Known(string path) =>
            Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM files WHERE owner=@o AND path=@p AND archived_at IS NULL AND deleted_at IS NULL AND missing=0",
                ("@o", Paths.User), ("@p", path)) ?? 0) > 0;

        public static List<FileItem> ActiveInDownloads() =>
            Db.Query("SELECT * FROM files WHERE owner=@o AND source='download' AND archived_at IS NULL AND deleted_at IS NULL AND missing=0",
                Map, ("@o", Paths.User));

        public static List<FileItem> ExpiredArchive(DateTime before) =>
            Db.Query("SELECT * FROM files WHERE deleted_at IS NULL AND archived_at IS NOT NULL AND archived_at < @b",
                Map, ("@b", before.ToString(Db.TimeFmt, CultureInfo.InvariantCulture)));

        public static void Moved(long id, string newPath) =>
            Db.Exec("UPDATE files SET path=@p, archived_at=@t WHERE id=@id", ("@p", newPath), ("@t", Db.Now()), ("@id", id));

        public static void MarkMissing(long id) => Db.Exec("UPDATE files SET missing=1 WHERE id=@id", ("@id", id));
        public static void MarkDeleted(long id) => Db.Exec("UPDATE files SET deleted_at=@t WHERE id=@id", ("@t", Db.Now()), ("@id", id));
    }

    /// <summary>
    /// Watches this account's Downloads folder for printable files, and moves old ones to the archive.
    /// Printed files move after a few hours; unprinted ones stay until the next day. Archived files are
    /// deleted after the retention period so customers' documents don't pile up.
    /// </summary>
    public class InboxWatcher : IDisposable
    {
        public event Action<FileItem> NewFile;
        private FileSystemWatcher _fsw;
        private Timer _scanTimer, _archiveTimer;
        private readonly Dictionary<string, (long size, DateTime seen)> _pending = new Dictionary<string, (long, DateTime)>();
        private int _busy;
        private DateTime _watchSince;

        public void Start()
        {
            var key = "watch.since." + Paths.User;
            var since = Settings.Get(key);
            if (string.IsNullOrEmpty(since))
            {
                // First run on this account: only pick up files from the last 24 hours, not years of old downloads.
                _watchSince = DateTime.Now.AddHours(-24);
                Settings.Set(key, _watchSince.ToString(Db.TimeFmt, CultureInfo.InvariantCulture));
            }
            else _watchSince = Db.ParseTime(since);

            try
            {
                Directory.CreateDirectory(Paths.Downloads);
                _fsw = new FileSystemWatcher(Paths.Downloads) { IncludeSubdirectories = false, EnableRaisingEvents = true };
                _fsw.Created += (s, e) => Kick();
                _fsw.Renamed += (s, e) => Kick();
                _fsw.Changed += (s, e) => Kick();
            }
            catch (Exception ex) { Log.Error("Watcher", ex); }

            _scanTimer = new Timer(_ => Scan(), null, 500, 3000);
            _archiveTimer = new Timer(_ => Housekeeping(), null, 15000, 15 * 60 * 1000);
        }

        private void Kick() => _scanTimer?.Change(400, 3000);

        private void Scan()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                if (!Directory.Exists(Paths.Downloads)) return;
                foreach (var f in new DirectoryInfo(Paths.Downloads).EnumerateFiles())
                {
                    try
                    {
                        if (!FileTypes.Printable(f.FullName)) continue;
                        if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        var when = f.CreationTime > f.LastWriteTime ? f.CreationTime : f.LastWriteTime;
                        if (when < _watchSince) continue;
                        if (FileStore.Known(f.FullName)) continue;

                        // Wait until the download has finished: same size on two passes and readable.
                        var key = f.FullName;
                        if (!_pending.TryGetValue(key, out var p) || p.size != f.Length)
                        {
                            _pending[key] = (f.Length, DateTime.Now);
                            continue;
                        }
                        if (f.Length == 0 || (DateTime.Now - p.seen).TotalSeconds < 1.5) continue;
                        try { using var s = f.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
                        catch { continue; }
                        _pending.Remove(key);

                        var id = FileStore.Register(f.FullName, "download", false);
                        var item = FileStore.Get(id);
                        if (item != null) NewFile?.Invoke(item);
                    }
                    catch (Exception ex) { Log.Error("Scan file " + f.Name, ex); }
                }
            }
            catch (Exception ex) { Log.Error("Scan", ex); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        public void Housekeeping()
        {
            try
            {
                var hours = Math.Max(0.5, Settings.GetDouble("archive.hours", 2));
                bool changed = false;
                foreach (var f in FileStore.ActiveInDownloads())
                {
                    if (!File.Exists(f.Path)) { FileStore.MarkMissing(f.Id); changed = true; continue; }
                    var printedLongAgo = f.Printed && Db.ParseTime(f.PrintedAt) < DateTime.Now.AddHours(-hours);
                    var fromEarlierDay = f.Added.Date < DateTime.Today;
                    if (!printedLongAgo && !fromEarlierDay) continue;
                    try
                    {
                        var dir = Paths.DayFolder(Paths.Archive, f.Added);
                        var dest = Paths.Unique(dir, f.Name);
                        File.Move(f.Path, dest);
                        FileStore.Moved(f.Id, dest);
                        changed = true;
                        Log.Info($"Archived {f.Name} -> {dest}");
                    }
                    catch (Exception ex) { Log.Error("Archive " + f.Name, ex); }
                }

                var days = Math.Max(1, Settings.GetInt("retention.days", 15));
                foreach (var f in FileStore.ExpiredArchive(DateTime.Now.AddDays(-days)))
                {
                    try
                    {
                        if (File.Exists(f.Path)) File.Delete(f.Path);
                        FileStore.MarkDeleted(f.Id);
                        changed = true;
                    }
                    catch (Exception ex) { Log.Error("Delete old " + f.Name, ex); }
                }
                CleanEmptyDayFolders(Paths.Archive);
                CleanEmptyDayFolders(Paths.Scans);
                CleanTemp();
                if (changed) FileStore.RaiseChanged();
            }
            catch (Exception ex) { Log.Error("Housekeeping", ex); }
        }

        private static void CleanEmptyDayFolders(string root)
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(root))
                    if (!Directory.EnumerateFileSystemEntries(d).Any() && Path.GetFileName(d) != DateTime.Today.ToString("yyyy-MM-dd"))
                        Directory.Delete(d);
            }
            catch { }
        }

        private static void CleanTemp()
        {
            try
            {
                foreach (var f in new DirectoryInfo(Paths.Temp).EnumerateFiles("*", SearchOption.AllDirectories))
                    if (f.LastWriteTime < DateTime.Now.AddDays(-1)) { try { f.Delete(); } catch { } }
            }
            catch { }
        }

        public void Dispose()
        {
            _fsw?.Dispose();
            _scanTimer?.Dispose();
            _archiveTimer?.Dispose();
        }
    }
}
