using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>Presentations: decks are kept here and copied to every PC.</summary>
public sealed partial class LiveServer
{
    private void OnSaveDeck(Session s, SaveDeck m)
    {
        if (!MayOperate(s.User!, Role.Presentations)) { Deny(s); return; }
        lock (_gate)
        {
            var deck = m.Deck.Clamped() with
            {
                Id = m.Deck.Id.StartsWith("deck-", StringComparison.Ordinal) && m.Deck.Id.Length <= 40 ? m.Deck.Id : Deck.NewId(),
                Updated = DateTime.UtcNow,
                UpdatedBy = s.User!.Name,
            };
            var decks = _store.Decks.Where(d => d.Id != deck.Id).ToList();
            decks.Insert(0, deck);
            if (decks.Count > Deck.MaxDecks)
            {
                s.Send(new Notice($"There can be {Deck.MaxDecks} presentations at most. Delete an old one first.", true));
                return;
            }
            _store.Decks = decks;
        }
        LibraryChanged();
    }

    private void OnDeleteDeck(Session s, DeleteDeck m)
    {
        if (!MayOperate(s.User!, Role.Presentations)) { Deny(s); return; }
        lock (_gate)
        {
            var decks = _store.Decks.ToList();
            if (decks.RemoveAll(d => d.Id == m.Id) == 0) return;
            _store.Decks = decks;
            _log.Write($"{s.User!.Name}: deleted a presentation");
        }
        LibraryChanged();
    }
}
