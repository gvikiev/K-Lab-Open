using System.Text.Json.Nodes;
using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>photo-sessions design §4.3, §5.3 action 1 / stage 1: SessionRegistry.</summary>
public sealed class SessionRegistryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 21, 4, 0, TimeSpan.FromHours(2));

    private readonly TempDirectory _temp = new();
    private readonly FixedTimeProvider _clock = new(T0);
    private readonly SessionStore _store;
    private readonly string _registryPath;

    public SessionRegistryTests()
    {
        _store = new SessionStore(_clock);
        _registryPath = _temp.Combine("appdata", "PentaxK200D", "sessions.json");
    }

    public void Dispose() => _temp.Dispose();

    private SessionRegistry NewRegistry() => new(_store, _registryPath, _clock);

    private SessionRegistryEntry Entry(string folderName, DateTimeOffset lastOpened, Guid? id = null)
    {
        var path = _temp.Combine(folderName);
        Directory.CreateDirectory(path);
        return new SessionRegistryEntry { Id = id ?? Guid.NewGuid(), Path = path, Name = folderName, LastOpenedAt = lastOpened };
    }

    [Fact]
    public void GetEntries_PicksUpAFileCreatedOrChangedByAnotherInstance()
    {
        // The start window reads the list before any session exists; a session registered afterwards by another
        // instance (or tool) must appear on the next read instead of the first read's empty cache living forever.
        var reader = NewRegistry();
        Assert.Empty(reader.GetEntries());

        var writer = NewRegistry();
        var a = Entry("A", T0);
        Assert.True(writer.AddOrTouch(a).Success);
        Assert.Equal([a.Id], reader.GetEntries().Select(e => e.Id));

        var b = Entry("B", T0.AddHours(1));
        Assert.True(writer.AddOrTouch(b).Success);
        // Last-write times can be coarse; make sure the second write is visibly newer on disk.
        File.SetLastWriteTimeUtc(_registryPath, File.GetLastWriteTimeUtc(_registryPath).AddSeconds(2));
        Assert.Equal([b.Id, a.Id], reader.GetEntries().Select(e => e.Id));
    }

    [Fact]
    public void AddOrTouch_ListsMostRecentFirst_AndPersists()
    {
        var registry = NewRegistry();
        var a = Entry("A", T0);
        var b = Entry("B", T0.AddHours(1));
        var c = Entry("C", T0.AddHours(-1));

        Assert.True(registry.AddOrTouch(a).Success);
        Assert.True(registry.AddOrTouch(b).Success);
        Assert.True(registry.AddOrTouch(c).Success);
        Assert.Equal(["B", "A", "C"], registry.GetEntries().Select(e => e.Name));

        // Touch A: newer time and a new name, same id -> moves to the top, no duplicate.
        Assert.True(registry.AddOrTouch(a with { Name = "A2", LastOpenedAt = T0.AddHours(2) }).Success);

        var reloaded = NewRegistry().GetEntries();
        Assert.Equal(["A2", "B", "C"], reloaded.Select(e => e.Name));
        Assert.All(reloaded, e => Assert.True(e.IsFolderAvailable));
        Assert.Null(NewRegistry().LoadWarning);

        var json = File.ReadAllText(_registryPath);
        var node = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(1, (int)node["schema"]!);
        Assert.Equal(3, node["sessions"]!.AsArray().Count);
        Assert.Contains("\"lastOpenedAt\": \"2026-11-17T23:04:00+02:00\"", json);
        Assert.False(File.Exists(_registryPath + ".part"));
        Assert.True(File.Exists(_registryPath + ".bak"));
    }

    [Fact]
    public void AddOrTouch_SameFolderWithNewId_ReplacesOldEntry()
    {
        var registry = NewRegistry();
        var old = Entry("Same", T0);
        registry.AddOrTouch(old);

        registry.AddOrTouch(old with { Id = Guid.NewGuid(), LastOpenedAt = T0.AddMinutes(1) });

        Assert.Single(registry.GetEntries());
    }

    [Fact]
    public void AddOrTouch_FromSession_UsesItsFolderAndTime()
    {
        var session = _store.Create(_temp.Combine("S"), "Session S", new SessionOptions()).Value!;
        var registry = NewRegistry();

        registry.AddOrTouch(session);

        var entry = Assert.Single(registry.GetEntries());
        Assert.Equal(session.Id, entry.Id);
        Assert.Equal(session.FolderPath, entry.Path);
        Assert.Equal("Session S", entry.Name);
        Assert.Equal(T0, entry.LastOpenedAt);
    }

    [Fact]
    public void Remove_DropsEntry_AndNeverTouchesTheFolder()
    {
        var registry = NewRegistry();
        var a = Entry("A", T0);
        var frame = _temp.WriteFile(@"A\Slide_0001.PEF", DateTime.UtcNow);
        registry.AddOrTouch(a);

        Assert.True(registry.Remove(a.Id).Success);

        Assert.Empty(NewRegistry().GetEntries());
        Assert.True(Directory.Exists(a.Path));
        Assert.True(File.Exists(frame));
        Assert.Equal(SessionResultCode.NotInRegistry, registry.Remove(a.Id).Code);
    }

    [Fact]
    public void Relocate_MatchingId_UpdatesPath()
    {
        var session = _store.Create(_temp.Combine("Old"), "Moved", new SessionOptions()).Value!;
        var registry = NewRegistry();
        registry.AddOrTouch(session);
        var newPath = _temp.Combine("New");
        Directory.Move(session.FolderPath, newPath);
        Assert.False(Assert.Single(registry.GetEntries()).IsFolderAvailable);

        var result = registry.Relocate(session.Id, newPath);

        Assert.True(result.Success, result.ToString());
        Assert.Equal(newPath, result.Value!.Path);
        var entry = Assert.Single(NewRegistry().GetEntries());
        Assert.Equal(newPath, entry.Path);
        Assert.True(entry.IsFolderAvailable);
    }

    [Fact]
    public void Relocate_MismatchedId_IsRefused()
    {
        var mine = _store.Create(_temp.Combine("Mine"), "Mine", new SessionOptions()).Value!;
        var other = _store.Create(_temp.Combine("Other"), "Other", new SessionOptions()).Value!;
        var registry = NewRegistry();
        registry.AddOrTouch(mine);

        var result = registry.Relocate(mine.Id, other.FolderPath);

        Assert.False(result.Success);
        Assert.Equal(SessionResultCode.IdMismatch, result.Code);
        Assert.Equal(mine.FolderPath, Assert.Single(registry.GetEntries()).Path);
    }

    [Fact]
    public void Relocate_ToFolderWithoutSession_IsRefused()
    {
        var mine = _store.Create(_temp.Combine("Mine"), "Mine", new SessionOptions()).Value!;
        var registry = NewRegistry();
        registry.AddOrTouch(mine);
        Directory.CreateDirectory(_temp.Combine("Empty"));

        Assert.Equal(SessionResultCode.NotASession, registry.Relocate(mine.Id, _temp.Combine("Empty")).Code);
    }

    [Fact]
    public void MissingFolder_IsFlagged_NotRemoved()
    {
        var registry = NewRegistry();
        var a = Entry("A", T0);
        var gone = Entry("Gone", T0.AddHours(1));
        registry.AddOrTouch(a);
        registry.AddOrTouch(gone);
        Directory.Delete(gone.Path);

        var entries = NewRegistry().GetEntries();

        Assert.Equal(2, entries.Count);
        Assert.False(entries.Single(e => e.Id == gone.Id).IsFolderAvailable);
        Assert.True(entries.Single(e => e.Id == a.Id).IsFolderAvailable);
        Assert.Contains(gone.Id.ToString(), File.ReadAllText(_registryPath));
    }

    [Fact]
    public void CorruptRegistry_IsMovedAside_AndStartsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_registryPath)!);
        File.WriteAllText(_registryPath, "{ \"schema\": 1, \"sessions\": [ {");

        var registry = NewRegistry();
        var entries = registry.GetEntries();

        Assert.Empty(entries);
        Assert.NotNull(registry.LoadWarning);
        var corrupt = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_registryPath)!, "sessions.json.corrupt-*"));
        Assert.Equal("{ \"schema\": 1, \"sessions\": [ {", File.ReadAllText(corrupt));
        Assert.False(File.Exists(_registryPath));

        Assert.True(registry.AddOrTouch(Entry("A", T0)).Success);
        Assert.Single(NewRegistry().GetEntries());
    }

    [Fact]
    public void InvalidEntries_AreSkippedWithWarning_UnknownTopLevelFieldsKept()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_registryPath)!);
        var good = Entry("Good", T0);
        File.WriteAllText(_registryPath, $$"""
            { "schema": 1, "futureField": "keep me", "sessions": [
              { "id": "{{good.Id}}", "path": "{{good.Path.Replace("\\", "\\\\")}}", "name": "Good", "lastOpenedAt": "2026-11-17T21:04:00+02:00" },
              { "id": null, "path": "C:\\x" },
              { "id": "{{Guid.NewGuid()}}", "path": "relative" }
            ] }
            """);

        var registry = NewRegistry();
        Assert.Single(registry.GetEntries());
        Assert.NotNull(registry.LoadWarning);

        registry.AddOrTouch(Entry("Second", T0.AddHours(1)));
        Assert.Equal("keep me", (string)JsonNode.Parse(File.ReadAllText(_registryPath))!["futureField"]!);
    }

    [Fact]
    public async Task ConcurrentWrites_AreSerialized_AndNothingIsLost()
    {
        var registry = NewRegistry();
        const int threads = 8;
        const int perThread = 25;
        var entries = Enumerable.Range(0, threads * perThread)
            .Select(i => Entry($"S{i:000}", T0.AddSeconds(i)))
            .ToArray();

        var tasks = Enumerable.Range(0, threads).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < perThread; i++)
            {
                var entry = entries[t * perThread + i];
                Assert.True(registry.AddOrTouch(entry).Success);
                Assert.True(registry.AddOrTouch(entry with { LastOpenedAt = entry.LastOpenedAt.AddDays(1) }).Success);
                _ = registry.GetEntries();
            }
        }));
        await Task.WhenAll(tasks);

        var reloaded = NewRegistry().GetEntries();
        Assert.Equal(threads * perThread, reloaded.Count);
        Assert.Equal(reloaded.OrderByDescending(e => e.LastOpenedAt).Select(e => e.Id), reloaded.Select(e => e.Id));
        Assert.False(File.Exists(_registryPath + ".part"));
    }
}
