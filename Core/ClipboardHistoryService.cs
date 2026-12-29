using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace AetherV2.Core;

public class ClipboardHistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Text { get; set; } = "";
    public bool Pinned { get; set; }
    public string CopiedAt { get; set; } = DateTime.Now.ToString("HH:mm");
}

/// <summary>
/// Lightweight browser clipboard history (up to 30 recent + pinned entries).
/// Uses Win32 GetClipboardSequenceNumber() so idle polls cost virtually 0 CPU.
/// </summary>
public class ClipboardHistoryService
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private readonly string _filePath;
    private readonly List<ClipboardHistoryItem> _items = [];
    private uint _lastSeq;
    private const int MaxUnpinned = 30;

    public IReadOnlyList<ClipboardHistoryItem> Items => _items;

    public ClipboardHistoryService(string profileDir)
    {
        Directory.CreateDirectory(profileDir);
        _filePath = Path.Combine(profileDir, "clipboard_history.json");
        _lastSeq = GetClipboardSequenceNumber();
        Load();
    }

    public void PollClipboard(bool isBrowserLocked)
    {
        if (isBrowserLocked) return;
        uint seq = GetClipboardSequenceNumber();
        if (seq == _lastSeq) return;
        _lastSeq = seq;

        try
        {
            if (!Clipboard.ContainsText()) return;
            var txt = Clipboard.GetText()?.Trim();
            if (string.IsNullOrWhiteSpace(txt) || txt.Length > 8000) return;
            if (txt.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                txt.StartsWith("dpapi:", StringComparison.OrdinalIgnoreCase))
                return;

            AddEntry(txt);
        }
        catch { }
    }

    public void AddEntry(string text)
    {
        var existing = _items.FirstOrDefault(x => x.Text == text);
        if (existing != null)
        {
            existing.CopiedAt = DateTime.Now.ToString("HH:mm");
            _items.Remove(existing);
            _items.Insert(0, existing);
        }
        else
        {
            _items.Insert(0, new ClipboardHistoryItem
            {
                Text = text,
                CopiedAt = DateTime.Now.ToString("HH:mm")
            });
        }

        // Trim unpinned items beyond MaxUnpinned
        var unpinned = _items.Where(x => !x.Pinned).ToList();
        if (unpinned.Count > MaxUnpinned)
        {
            foreach (var drop in unpinned.Skip(MaxUnpinned))
                _items.Remove(drop);
        }
        SortAndSave();
    }

    public void TogglePin(string id)
    {
        var item = _items.FirstOrDefault(x => x.Id == id);
        if (item == null) return;
        item.Pinned = !item.Pinned;
        SortAndSave();
    }

    public void Remove(string id)
    {
        _items.RemoveAll(x => x.Id == id);
        Save();
    }

    public void ClearUnpinned()
    {
        _items.RemoveAll(x => !x.Pinned);
        Save();
    }

    private void SortAndSave()
    {
        var pinned = _items.Where(x => x.Pinned).ToList();
        var normal = _items.Where(x => !x.Pinned).ToList();
        _items.Clear();
        _items.AddRange(pinned);
        _items.AddRange(normal);
        Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = LocalDataCrypto.ReadDecryptedText(_filePath, out bool wasPlain);
            var loaded = JsonSerializer.Deserialize<List<ClipboardHistoryItem>>(json);
            if (loaded != null) _items.AddRange(loaded);
            if (wasPlain) Save(); // Auto-upgrade legacy plaintext file to AES-256-GCM
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(_filePath) && LocalDataCrypto.IsEncryptedText(File.ReadAllText(_filePath, System.Text.Encoding.UTF8)))
                    throw new InvalidOperationException("Şifreli pano geçmişi açılamadı; dosyanın korunması için yükleme durduruldu.", ex);
            }
            catch (InvalidOperationException) { throw; }
            catch { }
        }
    }

    private void Save()
    {
        try
        {
            LocalDataCrypto.WriteEncryptedTextAtomic(_filePath, JsonSerializer.Serialize(_items));
        }
        catch { }
    }
}
