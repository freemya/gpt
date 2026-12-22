using System.Text.Json;

namespace GptLocal.AgentDesktop;

internal sealed class TaskStateStore
{
    private const int MaxRecords = 2000;
    private readonly object gate = new();
    private readonly string path = Path.Combine(@"D:\GPTLocalAgentData", "task-states.json");
    private Dictionary<string, TaskStateRecord> records = new(StringComparer.Ordinal);

    private sealed record TaskStateRecord(string State, string Type, DateTimeOffset UpdatedAt);

    public TaskStateStore()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            records = JsonSerializer.Deserialize<Dictionary<string, TaskStateRecord>>(
                File.ReadAllText(path)) ?? new(StringComparer.Ordinal);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (JsonException) { }
        catch (IOException) { }

        bool changed = false;
        foreach (string id in records.Keys.ToArray())
        {
            var record = records[id];
            if (record.State is "RECEIVED" or "QUEUED" or "RUNNING")
            {
                records[id] = record with { State = "INTERRUPTED", UpdatedAt = DateTimeOffset.Now };
                changed = true;
            }
        }
        if (changed) SaveCore();
    }

    public bool Contains(string taskId)
    {
        lock (gate) return records.Keys.Any(id =>
            string.Equals(id, taskId, StringComparison.OrdinalIgnoreCase));
    }

    public void SetState(string taskId, string state, string type)
    {
        lock (gate)
        {
            if (Guid.TryParse(taskId, out Guid parsed)) taskId = parsed.ToString("D");
            string? existingId = records.Keys.FirstOrDefault(id =>
                string.Equals(id, taskId, StringComparison.OrdinalIgnoreCase));
            if (existingId is not null) records.Remove(existingId);
            records[taskId] = new TaskStateRecord(state, type, DateTimeOffset.Now);
            if (records.Count > MaxRecords)
            {
                foreach (string oldId in records.OrderBy(x => x.Value.UpdatedAt)
                    .Take(records.Count - MaxRecords).Select(x => x.Key).ToArray())
                    records.Remove(oldId);
            }
            SaveCore();
        }
    }

    private void SaveCore()
    {
        string temporary = path + ".tmp";
        string json = JsonSerializer.Serialize(records);
        File.WriteAllText(temporary, json);
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }
}
