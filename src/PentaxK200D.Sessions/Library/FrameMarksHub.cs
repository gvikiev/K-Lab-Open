using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Library;

/// <summary>
/// Review RV-O4: Session and Review may show the same folder at once, so ratings, labels and rejects go through one
/// shared <see cref="FrameMarksDocument"/> per marks file. Documents are held weakly: while any holder keeps one, every
/// <see cref="Open"/> of the same folder returns it; when nobody does, the next open reads the file again.
/// </summary>
public sealed class FrameMarksHub
{
    private readonly object _gate = new();
    private readonly Dictionary<string, WeakReference<FrameMarksDocument>> _documents = new(StringComparer.OrdinalIgnoreCase);

    public FrameMarksDocument Open(PhotoSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var key = Path.GetFullPath(source.MarksFilePath);
        lock (_gate)
        {
            if (_documents.TryGetValue(key, out var weak) && weak.TryGetTarget(out var existing))
            {
                return existing;
            }

            var document = FrameMarksDocument.Load(source);
            _documents[key] = new WeakReference<FrameMarksDocument>(document);
            if (_documents.Count > 64)
            {
                foreach (var dead in _documents.Where(p => !p.Value.TryGetTarget(out _)).Select(p => p.Key).ToList())
                {
                    _documents.Remove(dead);
                }
            }

            return document;
        }
    }
}

/// <summary>Review RV-O4: the marks of one folder, shared by every view of it. Thread-safe; saving writes the whole
/// document, so one holder's save keeps the other's marks.</summary>
public sealed class FrameMarksDocument
{
    private readonly object _gate = new();
    private readonly Dictionary<string, FrameMark> _marks;
    private readonly PhotoSource _source;

    private FrameMarksDocument(PhotoSource source, Dictionary<string, FrameMark> marks)
    {
        _source = source;
        _marks = marks;
    }

    /// <summary>Raised after <see cref="Set"/>; the argument is the frame's key (see <see cref="KeyFor"/>). May be raised
    /// on any thread.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>A snapshot of the non-empty marks by key.</summary>
    public IReadOnlyDictionary<string, FrameMark> Marks
    {
        get
        {
            lock (_gate)
            {
                return new Dictionary<string, FrameMark>(_marks, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public string KeyFor(string filePath) => SessionMarksStore.Key(_source.FolderPath, filePath);

    /// <summary>Stores <paramref name="mark"/> (an empty mark removes the entry) and raises <see cref="Changed"/>.</summary>
    public void Set(FrameMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        var key = KeyFor(Path.Combine(_source.FolderPath, mark.RelativePath));
        lock (_gate)
        {
            if (mark.IsEmpty)
            {
                _marks.Remove(key);
            }
            else
            {
                _marks[key] = mark;
            }
        }

        Changed?.Invoke(this, key);
    }

    /// <summary>Writes the document; empty marks are left out. A session drops marks of files that no longer exist, like its
    /// own save always did; a plain folder (library cache) keeps them, and its save is refused while the folder itself is
    /// missing - a pulled card or an offline share must not empty its marks (final review I1). Never touches a photo.</summary>
    public bool TrySave(out string? error)
    {
        List<string> dropped = [];
        bool saved;
        // One writer at a time per document; the snapshot is taken inside so a later save never writes an older state.
        lock (_gate)
        {
            // Review finding (24 Nov 2026): a photo replaced under a marked name while this document was open loses that mark
            // here, instead of the mark being written with the new photo's facts.
            foreach (var replaced in SessionMarksStore.MarksOfReplacedPhotos(_source.FolderPath, _source.MarksFilePath, _marks.Values))
            {
                var key = KeyFor(Path.Combine(_source.FolderPath, replaced.RelativePath));
                _marks.Remove(key);
                dropped.Add(key);
            }

            var marks = _marks.Values.ToList();
            if (_source.IsSession)
            {
                saved = SessionMarksStore.TrySave(_source.FolderPath, marks, out error);
            }
            else if (!Directory.Exists(_source.FolderPath))
            {
                error = "The folder is no longer available.";
                saved = false;
            }
            else
            {
                saved = SessionMarksStore.TrySaveTo(_source.FolderPath, _source.MarksFilePath, marks, out error);
            }
        }

        foreach (var key in dropped)
        {
            Changed?.Invoke(this, key);
        }

        return saved;
    }

    internal static FrameMarksDocument Load(PhotoSource source)
    {
        var loaded = SessionMarksStore.LoadFrom(source.FolderPath, source.MarksFilePath);
        return new FrameMarksDocument(source, new Dictionary<string, FrameMark>(loaded, StringComparer.OrdinalIgnoreCase));
    }
}
