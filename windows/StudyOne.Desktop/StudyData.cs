using System.IO;
using System.Globalization;
using System.Text.Json;

namespace StudyOne.Desktop;

public sealed class StudyTask
{
    public long Id { get; set; }
    public string Type { get; set; } = "숙제 항목";
    public string Subject { get; set; } = "";
    public string Title { get; set; } = "";
    public string DueDate { get; set; } = "";
    public int Importance { get; set; } = 2;
    public bool Completed { get; set; }
}

public sealed class SchoolRecord
{
    public string EduCode { get; set; } = "";
    public string SchoolCode { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Address { get; set; } = "";
}

public sealed class TaskBackup
{
    public string Format { get; set; } = "studyone-backup";
    public int Schema { get; set; } = 1;
    public string ExportedAt { get; set; } = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public int Grade { get; set; } = 1;
    public string ClassName { get; set; } = "1";
    public SchoolRecord? School { get; set; }
    public List<StudyTask> Tasks { get; set; } = new();
}

public sealed class StudyProgressItem
{
    public string Id { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Material { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Status { get; set; } = "미완료";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDone => Status == "완료";
    public bool InExamScope { get; set; } = true;
    public long Revision { get; set; } = 1;
    public long UpdatedAt { get; set; }
}

public sealed class ProgressBackup
{
    public string Format { get; set; } = "studyone-progress";
    public int Schema { get; set; } = 1;
    public List<StudyProgressItem> Items { get; set; } = new();
}

public static class StudyData
{
    public const int MaximumBytes = 2_000_000;
    public static readonly string[] Statuses = { "확인 필요", "미완료", "진행 중", "완료" };
    public static readonly string[] Categories = {
        "개별 항목 (전날 못 다)", "정리 및 복습 항목", "수행 및 암기 항목",
        "숙제 항목", "기타 항목", "과제", "수행평가", "시험", "준비물"
    };

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StudyOneCanary");

    public static string TasksPath => Path.Combine(DataDirectory, "tasks.json");
    public static string ProgressPath => Path.Combine(DataDirectory, "progress.json");

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static TaskBackup LoadTasks() =>
        File.Exists(TasksPath) ? ParseTasks(ReadLimited(TasksPath)) : new TaskBackup();

    public static ProgressBackup LoadProgress() =>
        File.Exists(ProgressPath) ? ParseProgress(ReadLimited(ProgressPath)) : new ProgressBackup();

    public static byte[] ReadLimited(string path)
    {
        if (new FileInfo(path).Length > MaximumBytes)
            throw new InvalidDataException("StudyOne JSON 파일 크기는 최대 2MB입니다.");
        return File.ReadAllBytes(path);
    }

    // Initializers allow new empty stores in memory. They must never turn a
    // truncated, unrelated or ambiguous JSON document into an empty backup.
    private static T ParseStore<T>(byte[] data, string collection) where T : class
    {
        using var document = JsonDocument.Parse(data);
        var root = document.RootElement;
        var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (root.ValueKind != JsonValueKind.Object ||
            root.EnumerateObject().Any(field => !fields.Add(field.Name)) ||
            !fields.Contains("format") || !fields.Contains("schema") || !fields.Contains(collection))
            throw new InvalidDataException("백업에 필수 항목이 누락되었거나 같은 항목이 중복되었습니다.");
        return root.Deserialize<T>(JsonOptions)
            ?? throw new InvalidDataException("백업을 읽을 수 없습니다.");
    }

    public static TaskBackup ParseTasks(byte[] data)
    {
        if (data.Length > MaximumBytes) throw new InvalidDataException("일정 백업 파일이 너무 큽니다.");
        TaskBackup value = ParseStore<TaskBackup>(data, "tasks");
        if (value.Format != "studyone-backup" || value.Schema != 1 ||
            value.Grade is < 1 or > 6 || string.IsNullOrEmpty(value.ClassName) ||
            value.ClassName.Length > 3 || !value.ClassName.All(ch => ch >= '0' && ch <= '9') ||
            value.Tasks is null || value.Tasks.Count > 5000)
            throw new InvalidDataException("지원되지 않는 StudyOne 일정 백업입니다.");
        if (value.School != null && (string.IsNullOrEmpty(value.School.EduCode) ||
                                    string.IsNullOrEmpty(value.School.SchoolCode)))
            throw new InvalidDataException("학교 정보가 올바르지 않습니다.");
        HashSet<long> taskIds = new();
        foreach (StudyTask task in value.Tasks)
        {
            if (task is null || string.IsNullOrWhiteSpace(task.Title) || task.Title.Length > 500 ||
                task.Type is null || task.Subject is null || task.Importance is < 1 or > 3 ||
                !DateOnly.TryParseExact(task.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out _) || !taskIds.Add(task.Id))
                throw new InvalidDataException("손상되거나 중복된 학습 일정이 있습니다.");
        }
        return value;
    }

    public static ProgressBackup ParseProgress(byte[] data)
    {
        if (data.Length > MaximumBytes) throw new InvalidDataException("진도 백업 파일이 너무 큽니다.");
        ProgressBackup value = ParseStore<ProgressBackup>(data, "items");
        if (value.Format != "studyone-progress" || value.Schema != 1 ||
            value.Items is null || value.Items.Count > 2000)
            throw new InvalidDataException("지원되지 않는 StudyOne 진도 백업입니다.");
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (StudyProgressItem item in value.Items)
        {
            if (item is null || !Guid.TryParse(item.Id, out _) || !ids.Add(item.Id) ||
                string.IsNullOrWhiteSpace(item.Subject) || item.Subject.Length > 60 ||
                string.IsNullOrWhiteSpace(item.Material) || item.Material.Length > 120 ||
                string.IsNullOrWhiteSpace(item.Unit) || item.Unit.Length > 200 ||
                !Statuses.Contains(item.Status) ||
                item.Revision < 1 || item.UpdatedAt < 0)
                throw new InvalidDataException("손상되거나 중복된 진도 항목이 있습니다.");
        }
        return value;
    }

    public static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);

    public static void SaveTasks(TaskBackup backup) => SaveAtomic(TasksPath, SerializeAndValidateTasks(backup));

    public static void SaveProgress(ProgressBackup backup) =>
        SaveAtomic(ProgressPath, SerializeAndValidateProgress(backup));

    /// <summary>
    /// Explicit destructive import or consented append with a preserved
    /// original. The full JSON is checked before any write, disk bytes are compared
    /// with the approved preview, and the recovery copy is written first.
    /// </summary>
    public static string SaveProgressWithRecovery(
        ProgressBackup proposed, byte[]? approvedOriginal, string? destination = null) =>
        ReplaceWithRecovery(destination ?? ProgressPath, "progress",
            SerializeAndValidateProgress(proposed), approvedOriginal,
            SerializeAndValidateProgress(new ProgressBackup()));

    public static string SaveTasksWithRecovery(
        TaskBackup proposed, byte[]? approvedOriginal, string? destination = null) =>
        ReplaceWithRecovery(destination ?? TasksPath, "tasks",
            SerializeAndValidateTasks(proposed), approvedOriginal,
            SerializeAndValidateTasks(new TaskBackup()));

    private static string ReplaceWithRecovery(string path, string kind, byte[] next,
        byte[]? approvedOriginal, byte[] empty)
    {
        path = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(path)!;
        void CheckOriginal()
        {
            if (StudyPortableBundle.Pending(directory).Count != 0)
                throw new InvalidDataException("중단된 4종 가져오기를 먼저 복구하세요.");
            byte[]? current = File.Exists(path) ? ReadLimited(path) : null;
            if (approvedOriginal is null ? current is not null :
                current is null || !current.SequenceEqual(approvedOriginal))
                throw new InvalidDataException("확인 중 원본이 변경됐습니다. 다시 검토하세요.");
        }

        CheckOriginal();
        // A consented repair may replace malformed bytes. Retain them verbatim.
        string backup = Path.Combine(directory, "Recovery",
            $"StudyOne-{kind}-before-replace-" + Guid.NewGuid().ToString("N") + ".json");
        byte[] old = approvedOriginal ?? empty;
        SaveAtomic(backup, old);
        if (!ReadLimited(backup).SequenceEqual(old))
            throw new IOException("기존 원본의 복구 사본을 검증하지 못했습니다.");
        CheckOriginal();
        SaveAtomic(path, next);
        return backup;
    }

    public static byte[] SerializeAndValidateTasks(TaskBackup backup)
    {
        byte[] bytes = Serialize(backup);
        ParseTasks(bytes);
        return bytes;
    }

    public static byte[] SerializeAndValidateProgress(ProgressBackup backup)
    {
        byte[] bytes = Serialize(backup);
        ParseProgress(bytes);
        return bytes;
    }

    public static void SaveAtomic(string path, byte[] data) =>
        WriteAtomic(path, data, MaximumBytes);

    // Limit the larger write allowance to valid, freshly encoded bundles.
    public static void SaveBundle(string path, StudyPortableBundle.Snapshot snapshot) =>
        WriteAtomic(path, System.Text.Encoding.UTF8.GetBytes(StudyPortableBundle.Encode(snapshot)),
            StudyPortableBundle.Limit);

    private static void WriteAtomic(string path, byte[] data, int limit)
    {
        if (data.Length > limit) throw new InvalidDataException("백업 크기 제한을 초과했습니다.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(data);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static long NowMillis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
