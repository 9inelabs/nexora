using Nexora.App.Services;
using Nexora.Core.Model;

namespace Nexora.App.ViewModels;

/// <summary>PowerPoint and PDF: bringing decks in and sending them out.</summary>
public sealed partial class PresentationsSectionViewModel
{
    /// <summary>What the last import or export said ("2 charts left out"), for the banner over the editor.</summary>
    public string? FileReport { get; private set; }

    /// <summary>Set while an import is copying files (progress text), null otherwise.</summary>
    public string? Busy { get; private set; }

    public void ClearFileReport()
    {
        FileReport = null;
        StateChanged?.Invoke();
    }

    private void SetBusy(string? text)
    {
        Busy = text;
        StateChanged?.Invoke();
    }

    /// <summary>Opens a PowerPoint file as a new deck: editable, or as a picture of each slide.</summary>
    public async Task ImportAsync(string path, bool asPictures)
    {
        if (!MayEdit || Live.Client is not { } c) return;
        FlushSave();
        var progress = new Progress<string>(SetBusy);
        try
        {
            SetBusy("Opening " + Path.GetFileName(path) + "…");
            Task<string> Upload(string file) => c.UploadAsync("media", Path.GetFileName(file), file);
            var (deck, notes) = asPictures || !Path.GetExtension(path).StartsWith(".p", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
                ? await DeckFiles.ImportAsPicturesAsync(path, Upload, progress)
                : await DeckFiles.ImportPptxAsync(path, Upload, progress);
            Deck = null;
            Open(deck);
            SlideIndex = 0;
            await SaveAsync();
            var count = deck.Slides.Count;
            FileReport = $"{deck.Title}: {count} slide{(count == 1 ? "" : "s")} came in." + (notes.Count > 0 ? " " + string.Join(" ", notes) : " Everything came across.");
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            FileReport = "That file could not be opened: " + ex.Message;
        }
        finally
        {
            SetBusy(null);
        }
    }

    /// <summary>Saves the deck as an editable PowerPoint file.</summary>
    public void ExportPptx(string path)
    {
        if (Deck is not { } d) return;
        try
        {
            var notes = DeckFiles.ExportPptx(d, path);
            FileReport = $"Saved {Path.GetFileName(path)}." + (notes.Count > 0 ? " Changed on the way: " + string.Join("; ", notes) + "." : "");
        }
        catch (Exception ex)
        {
            FileReport = "The PowerPoint file could not be saved: " + ex.Message;
        }
        StateChanged?.Invoke();
    }

    /// <summary>Saves the deck as a PDF, a page a slide.</summary>
    public void ExportPdf(string path)
    {
        if (Deck is not { } d) return;
        try
        {
            var pages = DeckFiles.ExportPdf(d, path);
            FileReport = $"Saved {Path.GetFileName(path)} ({pages} page{(pages == 1 ? "" : "s")}, hidden slides left out).";
        }
        catch (Exception ex)
        {
            FileReport = "The PDF could not be saved: " + ex.Message;
        }
        StateChanged?.Invoke();
    }
}
