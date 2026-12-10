// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// La revisione dei corsi: per ogni scheda di una lezione le forme approvate fra cui il curatore sceglie quella del corso
/// (quella che il corso insegna; le altre restano nell'archivio). La scelta segue la forma se viene corretta e sparisce quando
/// la forma non è più approvata (vedi `CourseChoices`).
/// </summary>
public static partial class ReviewEndpoints
{
    /// <summary>`ProposalId` nullo = toglie la scelta.</summary>
    public record CourseChoiceRequest(string? Language, Guid? UnitId, Guid? ProposalId);

    public static void MapReviewCourse(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/review/course", async (string language, int? lesson, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;

            var cards = await CourseEndpoints.Cards(db, lesson, ct);
            // Le unità che hanno forme da scegliere: la scheda stessa (tabelle e frasi) e la parola dell'archivio (se la scheda ne ha una).
            var wordUnits = cards.Where(c => c.Card.WordUnitId is not null && c.Card.WordUnitId != c.Card.UnitId).Select(c => c.Card.WordUnitId!.Value);
            var units = cards.Select(c => c.Card.UnitId).Concat(wordUnits).Distinct().ToList();
            var approved = await db.Proposals.AsNoTracking()
                .Where(p => units.Contains(p.UnitId) && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
                .OrderBy(p => p.DecidedAt).ThenBy(p => p.Text).Select(p => new { p.Id, p.UnitId, p.Text, p.Place }).ToListAsync(ct);
            var chosen = await db.CourseChoices.AsNoTracking().Where(c => units.Contains(c.UnitId) && c.LanguageCode == language)
                .ToDictionaryAsync(c => c.UnitId, c => c.ProposalId, ct);
            var forms = await CourseView.FormsAsync(db, approved.Select(a => a.Id), ct);
            var byUnit = approved.ToLookup(a => a.UnitId);
            var unitTexts = await db.Units.AsNoTracking().Where(u => units.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Text, ct);

            object Option(Guid unit, string level, CardInfo card) => byUnit[unit].Select(a => new
            {
                unitId = unit, proposalId = a.Id, text = a.Text, place = a.Place, chosen = chosen.GetValueOrDefault(unit) == a.Id, level,
                forms = level == "card" ? CourseView.FormsDto(card, forms.GetValueOrDefault(a.Id)) : [],
            });

            var items = cards.Select(c =>
            {
                var levels = new List<(Guid Unit, string Level)>();
                if (c.Card.WordUnitId is { } word && word != c.Card.UnitId) levels.Add((word, "word"));
                levels.Add((c.Card.UnitId, c.Card.WordUnitId == c.Card.UnitId ? "word" : "card"));
                var options = levels.SelectMany(l => (IEnumerable<object>)Option(l.Unit, l.Level, c)).ToList();
                // «Da scegliere»: c'è una forma approvata e nessuna è la scelta del corso.
                var toChoose = levels.Any(l => byUnit[l.Unit].Any() && !chosen.ContainsKey(l.Unit));
                return new { card = CourseView.CardDto(c), text = unitTexts.GetValueOrDefault(c.Card.WordUnitId ?? c.Card.UnitId, ""), options, toChoose };
            }).ToList();
            return Results.Ok(new { language, lesson, toChoose = items.Count(i => i.toChoose), cards = items });
        });

        app.MapPut("/v1/review/course/choice", async (CourseChoiceRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var language = req.Language ?? "";
            var (user, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;
            if (req.UnitId is not { } unitId) return Results.Json(new { error = "invalid_choice" }, statusCode: 422);
            // Si sceglie solo su ciò che una scheda del corso raccoglie: la scheda stessa o la sua parola dell'archivio.
            if (!await db.CourseCards.AnyAsync(c => c.UnitId == unitId || c.WordUnitId == unitId, ct))
                return Results.NotFound(new { error = "not_found" });

            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // La stessa fila di ogni decisione sulla frase: una correzione o un «Togli» fatti nello stesso momento aspettano o trovano già tutto cambiato.
            await LockUnit(db, unitId, language, ct);
            var unitText = await db.Units.AsNoTracking().Where(u => u.Id == unitId).Select(u => u.Text).SingleAsync(ct);
            var current = await db.CourseChoices.SingleOrDefaultAsync(c => c.UnitId == unitId && c.LanguageCode == language, ct);
            if (req.ProposalId is not { } proposalId)
            {
                if (current is not null)
                {
                    db.CourseChoices.Remove(current);
                    db.Record(now, user!.Id, StaffActionKinds.CourseFormChosen, language: language, proposal: current.ProposalId, detail: $"«{Short(unitText)}»: scelta tolta");
                    await db.SaveChangesAsync(ct);
                }
                await tx.CommitAsync(ct);
                return Results.NoContent();
            }

            var proposal = await db.Proposals.AsNoTracking().SingleOrDefaultAsync(p => p.Id == proposalId, ct);
            // Vale solo una forma approvata di quell'unità e di quella lingua.
            if (proposal is null || proposal.Status != ProposalStatus.Approved || proposal.UnitId != unitId || proposal.LanguageCode != language)
                return Results.Json(new { error = "not_approved" }, statusCode: 409);
            if (current is null)
                db.CourseChoices.Add(new CourseChoice { UnitId = unitId, LanguageCode = language, ProposalId = proposalId, ChosenById = user!.Id, ChosenAt = now });
            else if (current.ProposalId != proposalId)
            {
                current.ProposalId = proposalId;
                current.ChosenById = user!.Id;
                current.ChosenAt = now;
            }
            else return Results.NoContent();
            db.Record(now, user!.Id, StaffActionKinds.CourseFormChosen, language: language, proposal: proposalId, detail: $"«{Short(unitText)}» → «{Short(proposal.Text)}»");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
    }
}
