using Microsoft.Data.Sqlite;

namespace Enoptimizer.Core;

/// <summary>Local history (SQLite engine that ships with Windows: winsqlite3.dll). One connection, serialized by a lock.</summary>
public static class Db
{
    static readonly object Gate = new();
    static SqliteConnection? _c;
    public static string FilePath => Path.Combine(AppPaths.Data, "history.db");
    static SqliteConnection C
    {
        get
        {
            if (_c != null) return _c;
            SQLitePCL.Batteries_V2.Init();
            var c = new SqliteConnection($"Data Source={FilePath};Pooling=False");
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;
                CREATE TABLE IF NOT EXISTS samples(ts INTEGER PRIMARY KEY, cpu REAL, cput REAL, cpuw REAL, gpu REAL, gput REAL, gpuw REAL, ram REAL, disk REAL, down REAL, up REAL, watt REAL, active INTEGER);
                CREATE TABLE IF NOT EXISTS energy(hour INTEGER PRIMARY KEY, wh REAL NOT NULL, cost REAL NOT NULL, seconds REAL NOT NULL, measured REAL NOT NULL);
                CREATE TABLE IF NOT EXISTS games(id INTEGER PRIMARY KEY, name TEXT, start INTEGER, end INTEGER, fps REAL, low1 REAL, low01 REAL, frametime REAL, cpu REAL, gpu REAL, gput REAL, cput REAL, ram REAL, vram REAL, wh REAL, cost REAL, frames BLOB);
                CREATE TABLE IF NOT EXISTS backups(id INTEGER PRIMARY KEY, ts INTEGER, kind TEXT, key TEXT, title TEXT, data TEXT, reverted INTEGER DEFAULT 0);
                CREATE TABLE IF NOT EXISTS devices(mac TEXT PRIMARY KEY, ip TEXT, name TEXT, alias TEXT, vendor TEXT, kind TEXT, trusted INTEGER DEFAULT 0, first INTEGER, last INTEGER, network TEXT, bytes INTEGER DEFAULT 0);
                CREATE TABLE IF NOT EXISTS bench(id INTEGER PRIMARY KEY, ts INTEGER, kind TEXT, metric TEXT, value REAL, unit TEXT);
                CREATE TABLE IF NOT EXISTS installs(id INTEGER PRIMARY KEY, ts INTEGER, action TEXT, app TEXT, name TEXT, version TEXT, ok INTEGER, note TEXT);
                CREATE TABLE IF NOT EXISTS notes(id INTEGER PRIMARY KEY, ts INTEGER, kind TEXT, level INTEGER, title TEXT, body TEXT, page TEXT, seen INTEGER DEFAULT 0);
                CREATE TABLE IF NOT EXISTS appuse(day INTEGER, name TEXT, cpusec REAL, ramavg REAL, samples INTEGER, PRIMARY KEY(day,name));
                CREATE TABLE IF NOT EXISTS boots(ts INTEGER PRIMARY KEY, total INTEGER, main INTEGER, post INTEGER);
                CREATE TABLE IF NOT EXISTS speed(ts INTEGER PRIMARY KEY, down REAL, up REAL, ping REAL, jitter REAL, loss REAL);
                """;
            cmd.ExecuteNonQuery();
            // Database upgrades: each step runs once, in order, inside a transaction. Rows are converted, never dropped.
            cmd.CommandText = "PRAGMA user_version"; int v = Convert.ToInt32(cmd.ExecuteScalar());
            if (v < 2)
            {
                using var t = c.BeginTransaction(); cmd.Transaction = t; cmd.CommandText = Script("v2.sql"); cmd.ExecuteNonQuery(); cmd.CommandText = "PRAGMA user_version=2"; cmd.ExecuteNonQuery(); t.Commit(); cmd.Transaction = null;
            }
            return _c = c;
        }
    }
    static string Script(string name) { using var r = new StreamReader(typeof(Db).Assembly.GetManifestResourceStream(name)!); return r.ReadToEnd(); }
    public static long Unix(DateTime t) => new DateTimeOffset(t).ToUnixTimeSeconds();
    public static DateTime Time(long u) => DateTimeOffset.FromUnixTimeSeconds(u).LocalDateTime;
    static SqliteCommand Make(string sql, object?[] a)
    {
        var c = C.CreateCommand(); c.CommandText = sql;
        for (int i = 0; i < a.Length; i++) c.Parameters.AddWithValue("$" + (i + 1), a[i] ?? DBNull.Value);
        return c;
    }
    public static int Exec(string sql, params object?[] a) { lock (Gate) { using var c = Make(sql, a); return c.ExecuteNonQuery(); } }
    public static long Insert(string sql, params object?[] a) { lock (Gate) { using var c = Make(sql + "; SELECT last_insert_rowid();", a); return Convert.ToInt64(c.ExecuteScalar()); } }
    public static List<T> Query<T>(string sql, Func<Row, T> map, params object?[] a)
    {
        lock (Gate) { using var c = Make(sql, a); using var r = c.ExecuteReader(); var l = new List<T>(); var row = new Row(r); while (r.Read()) l.Add(map(row)); return l; }
    }
    public static double? Scalar(string sql, params object?[] a) { lock (Gate) { using var c = Make(sql, a); var v = c.ExecuteScalar(); return v is null or DBNull ? null : Convert.ToDouble(v); } }
    public static void Prune(int days)
    {
        var t = Unix(DateTime.Now.AddDays(-days));
        Exec("DELETE FROM samples WHERE ts<$1", t); Exec("DELETE FROM notes WHERE ts<$1", t); Exec("DELETE FROM appuse WHERE day<$1", t / 86400);
    }
    public static void ClearHistory() { foreach (var t in new[] { "samples", "energy", "games", "notes", "appuse", "bench", "speed", "devices", "installs", "boots" }) Exec($"DELETE FROM {t}"); Exec("VACUUM"); }
    public static void Close() { lock (Gate) { _c?.Dispose(); _c = null; } }
}
public sealed class Row(SqliteDataReader r)
{
    public long L(int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
    public double D(int i) => r.IsDBNull(i) ? 0 : r.GetDouble(i);
    public double? N(int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
    public string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
    public bool B(int i) => L(i) != 0;
    public DateTime T(int i) => Db.Time(L(i));
    public byte[]? Blob(int i) => r.IsDBNull(i) ? null : (byte[])r.GetValue(i);
}

public sealed record Backup(long Id, DateTime Time, string Kind, string Key, string Title, string Data, bool Reverted)
{ public string Text => Kind == "tweak" ? Tweaks.All.FirstOrDefault(t => t.Id == Key)?.Name ?? Title : Title; }
public static class Backups
{
    public static long Add(string kind, string key, string title, string data) => Db.Insert("INSERT INTO backups(ts,kind,key,title,data) VALUES($1,$2,$3,$4,$5)", Db.Unix(DateTime.Now), kind, key, title, data);
    public static List<Backup> All(string? kind = null) => Db.Query("SELECT id,ts,kind,key,title,data,reverted FROM backups WHERE $1 IS NULL OR kind=$1 ORDER BY id DESC", r => new Backup(r.L(0), r.T(1), r.S(2), r.S(3), r.S(4), r.S(5), r.B(6)), kind);
    public static Backup? Last(string kind, string key) => All(kind).FirstOrDefault(b => b.Key == key && !b.Reverted);
    public static void MarkReverted(long id) => Db.Exec("UPDATE backups SET reverted=1 WHERE id=$1", id);
}
