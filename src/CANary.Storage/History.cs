using CANary.Core;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace CANary.Storage;

public sealed class History(string directory)
{
    private readonly string path = Path.Combine(directory, "canary.db");
    public static History Local { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CANary"));

    public string Usage()
    {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
        return $"History   {(File.Exists(path) ? new FileInfo(path).Length : 0) / 1048576d:F1} MB" +
            (drive.AvailableFreeSpace < 512L * 1048576 ? "   ·   Low disk space" : "");
    }

    private SqliteConnection Connect()
    {
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory,"Backups"));
        Directory.CreateDirectory(Path.Combine(directory,"Logs"));
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Pooling = ReferenceEquals(this,Local), ForeignKeys = true, DefaultTimeout = 2 }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            long version = (long)cmd.ExecuteScalar()!;
            if (version > 1) throw new InvalidDataException("A newer CANary version is required.");
            if (version == 0)
            {
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    BEGIN IMMEDIATE;
                    CREATE TABLE IF NOT EXISTS sessions(id INTEGER PRIMARY KEY AUTOINCREMENT, info TEXT, scan TEXT, report TEXT);
                    CREATE TABLE IF NOT EXISTS entries(session INTEGER REFERENCES sessions ON DELETE CASCADE, data TEXT);
                    CREATE INDEX IF NOT EXISTS by_session ON entries(session);
                    PRAGMA user_version=1;
                    COMMIT;
                    """;
                cmd.ExecuteNonQuery();
            }
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public List<SessionInfo> List()
    {
        using var db = Connect();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,info FROM sessions ORDER BY id DESC";
        using var reader = cmd.ExecuteReader();
        List<SessionInfo> list = [];
        while (reader.Read())
            list.Add(JsonSerializer.Deserialize<SessionInfo>(reader.GetString(1))! with { Id = reader.GetInt64(0) });
        return list;
    }

    public Session Open(long id)
    {
        using var db = Connect();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT info,scan,report FROM sessions WHERE id=$id;
            SELECT data FROM entries WHERE session=$id ORDER BY rowid
            """;
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new InvalidDataException("Session no longer exists.");
        var info = JsonSerializer.Deserialize<SessionInfo>(reader.GetString(0))! with { Id = id };
        var scan = JsonSerializer.Deserialize<ScanResult>(reader.GetString(1));
        var report = reader.IsDBNull(2) ? null : reader.GetString(2);
        reader.NextResult();
        List<Entry> entries = [];
        while (reader.Read()) entries.Add(JsonSerializer.Deserialize<Entry>(reader.GetString(0))!);
        entries = entries.OrderBy(e=>e.Ms).ToList();
        return new(info with { Duration = Math.Max(info.Duration, entries.LastOrDefault()?.Ms ?? 0) }, entries, scan, report);
    }

    public long Save(Session session)
    {
        using var db = Connect();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sessions(info,scan,report)
            VALUES(json_set($info,'$.Vehicle.Name',coalesce(
                (SELECT json_extract(info,'$.Vehicle.Name') FROM sessions
                 WHERE json_extract(info,'$.Vehicle.Key')=json_extract($info,'$.Vehicle.Key') LIMIT 1),
                json_extract($info,'$.Vehicle.Name'))),$scan,$report);
            SELECT last_insert_rowid()
            """;
        cmd.Parameters.AddWithValue("$info", JsonSerializer.Serialize(session.Info));
        cmd.Parameters.AddWithValue("$scan", JsonSerializer.Serialize(session.Scan));
        cmd.Parameters.AddWithValue("$report", (object?)session.Report ?? DBNull.Value);
        long id = (long)cmd.ExecuteScalar()!;
        Insert(db, tx, id, session.Items);
        tx.Commit();
        return id;
    }

    private static void Insert(SqliteConnection db, SqliteTransaction tx, long id, IEnumerable<Entry> entries)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO entries VALUES($id,$data)";
        cmd.Parameters.AddWithValue("$id", id);
        var data = cmd.Parameters.Add("$data", SqliteType.Text);
        foreach (var entry in entries)
        {
            data.Value = JsonSerializer.Serialize(entry);
            cmd.ExecuteNonQuery();
        }
    }

    public void Append(long id, Entry item)
    {
        using var db = Connect();
        using var tx = db.BeginTransaction();
        Insert(db, tx, id, [item]);
        tx.Commit();
    }

    internal void Finish(long id, SessionInfo info) =>
        Change("UPDATE sessions SET info=json_set($value,'$.Vehicle.Name',json_extract(info,'$.Vehicle.Name')) WHERE id=$id", id, JsonSerializer.Serialize(info));

    public void Rename(Vehicle vehicle) =>
        Change("UPDATE sessions SET info=json_set(info,'$.Vehicle.Name',$value) WHERE json_extract(info,'$.Vehicle.Key')=$id",
            vehicle.Key, vehicle.Name);

    public void Delete(long id) => Change("DELETE FROM sessions WHERE id=$id", id);

    private void Change(string sql, object id, string? value = null)
    {
        using var db = Connect();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        if (value != null) cmd.Parameters.AddWithValue("$value", value);
        if (cmd.ExecuteNonQuery() == 0) throw new InvalidDataException("Session no longer exists.");
    }
}
