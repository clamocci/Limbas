// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Limbas.Infrastructure.Auth;

/// <summary>Toglie ciò che non serve più: sessioni, link e accessi esterni scaduti (le righe di external_logins degli utenti cancellati se ne vanno a cascata), indirizzi mai confermati (privacy, §4).</summary>
public static class Cleanup
{
    /// <summary>Il file di una voce rifiutata, o tolta da un curatore, resta il tempo di poter tornare indietro, poi si cancella.</summary>
    public static readonly TimeSpan RejectedVoiceGrace = TimeSpan.FromMinutes(10);

    public static async Task RunOnceAsync(LimbasDb db, DateTimeOffset now, CancellationToken ct, AudioStore? audio = null, Images.AvatarStore? avatars = null)
    {
        try
        {
            if (avatars is not null)
            {
                // I file delle immagini senza una riga che li indichi (un invio perso per strada) si tolgono, dopo un po' di tolleranza.
                var known = (await db.Users.AsNoTracking().Where(u => u.AvatarFile != null).Select(u => u.AvatarFile!).ToListAsync(ct)).ToHashSet();
                foreach (var key in avatars.Orphans(known, now - RejectedVoiceGrace)) avatars.Delete(key);
            }
            // Una voce rimasta in attesa su una proposta ritirata o rifiutata (un passaggio saltato per un blocco) non conta più né tiene un posto: si ritira.
            await db.Recordings.Where(r => r.Status == RecordingStatus.Pending
                    && db.Proposals.Any(p => p.Id == r.ProposalId && (p.Status == ProposalStatus.Withdrawn || p.Status == ProposalStatus.Rejected)))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RecordingStatus.Withdrawn).SetProperty(r => r.DecidedAt, now), ct);
            if (audio is not null)
            {
                // Tutto ciò che non è più in attesa né approvato non tiene file (le righe restano).
                var limit = now - RejectedVoiceGrace;
                var gone = await db.Recordings.AsNoTracking().Where(r => r.FileName != null
                    && (r.Status == RecordingStatus.Withdrawn
                        || ((r.Status == RecordingStatus.Rejected || r.Status == RecordingStatus.Removed) && (r.DecidedAt == null || r.DecidedAt <= limit)))).ToListAsync(ct);
                foreach (var r in gone)
                {
                    // Solo se la riga è ancora in quello stato: un «Annulla» arrivato nel frattempo tiene il suo file.
                    if (await db.Recordings.Where(x => x.Id == r.Id && x.Status == r.Status && x.FileName == r.FileName)
                            .ExecuteUpdateAsync(s => s.SetProperty(x => x.FileName, (string?)null), ct) == 1)
                        audio.Delete(r.FileName);
                }
            }
            await ReadingsAsync(db, now, ct, audio);
            await db.Sessions.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync(ct);
            await db.LoginTokens.Where(t => t.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
            await db.ExternalLoginStates.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(ct);
            // Chi si è registrato e non ha mai confermato l'indirizzo: dopo 24 ore la registrazione (indirizzo, username e password) sparisce.
            await db.Users.Where(u => !u.IsAdmin && u.EmailConfirmedAt == null && u.CreatedAt < now.AddHours(-24)
                    && !db.Proposals.Any(p => p.AuthorId == u.Id)
                    && !db.Curators.Any(c => c.UserId == u.Id))
                .ExecuteDeleteAsync(ct);
            // Dopo i file delle voci: ciò che ha passato il suo tempo di conservazione.
            await Retention.RunOnceAsync(db, now, ct);
        }
        finally
        {
            // La scadenza dei testi cercati è una promessa dell'informativa: si fa anche se un passo di prima non è riuscito.
            await Retention.SearchTermsAsync(db, now, ct);
        }
    }

    /// <summary>
    /// Le letture delle poesie seguono il loro testo: se non è più in attesa né pubblicato (ritirato, rifiutato, tolto) la registrazione non resta
    /// viva; ciò che non è più vivo non tiene file; una riga rimasta senza il suo elemento (cancellato) se ne va col file. Di solito lo fa già chi
    /// decide: questo giro copre ogni altra strada.
    /// </summary>
    private static async Task ReadingsAsync(LimbasDb db, DateTimeOffset now, CancellationToken ct, AudioStore? audio)
    {
        foreach (var (item, status) in new[] { (CultureStatus.Withdrawn, RecordingStatus.Withdrawn), (CultureStatus.Rejected, RecordingStatus.Rejected), (CultureStatus.Removed, RecordingStatus.Removed) })
            await db.CultureReadings.Where(r => (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved)
                    && db.CultureItems.Any(i => i.Id == r.ItemId && i.Status == item))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status).SetProperty(r => r.DecidedAt, now), ct);
        if (audio is null) return;
        var limit = now - RejectedVoiceGrace;
        var gone = await db.CultureReadings.AsNoTracking()
            .Where(r => r.ItemId == null || (r.FileName != null && r.Status != RecordingStatus.Pending && r.Status != RecordingStatus.Approved
                && (r.Status != RecordingStatus.Removed || r.DecidedAt == null || r.DecidedAt <= limit))).ToListAsync(ct);
        foreach (var r in gone)
        {
            // Prima il file: se qualcosa va storto la riga resta e si riprova al giro dopo.
            audio.Delete(r.FileName);
            if (r.ItemId is null) await db.CultureReadings.Where(x => x.Id == r.Id).ExecuteDeleteAsync(ct);
            else await db.CultureReadings.Where(x => x.Id == r.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.FileName, (string?)null), ct);
        }
    }
}

public class CleanupService(IServiceScopeFactory scopes, TimeProvider clock, ILogger<CleanupService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Cleanup.RejectedVoiceGrace);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await Cleanup.RunOnceAsync(scope.ServiceProvider.GetRequiredService<LimbasDb>(), clock.GetUtcNow(), stop,
                    scope.ServiceProvider.GetRequiredService<AudioStore>(), scope.ServiceProvider.GetRequiredService<Images.AvatarStore>());
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError("Pulizia non riuscita: {Tipo}", e.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
