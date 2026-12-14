# Sicurezza

## Come segnalare un difetto

**Non aprire una issue né una pull request pubblica** per un difetto di sicurezza: finché non è corretto, chiunque la leggerebbe.

Scrivi a **supporto@limbas.app**, oppure usa «Report a vulnerability» nella scheda *Security* di questo repository su GitHub (segnalazione privata).
Aiuta molto: cosa hai trovato, come ripeterlo (indirizzo, passi, una richiesta d'esempio) e che cosa potrebbe fare chi lo sfrutta. Non servono prove di sfruttamento: basta che si capisca.

Rispondiamo in genere **entro 7 giorni** per dire che abbiamo ricevuto la segnalazione, e ti teniamo aggiornato sulla correzione. Chiediamo di non rendere pubblico il difetto prima che sia corretto;
se vuoi, ti citiamo nelle note di rilascio.

## Cosa conta

Il sito [limbas.app](https://limbas.app) e il codice di questo repository: accessi e sessioni, permessi dei curatori e degli amministratori, caricamento di voci e immagini, posta, il servizio dell'accesso riservato.
Contano molto i difetti che espongono **dati delle persone** (email, voci, immagini di profilo) o permettono di **cambiare contenuti senza passare dalla revisione**.

Fuori portata: attacchi che chiedono accesso fisico, ingegneria sociale verso chi gestisce il servizio, prove di carico o scansioni automatiche aggressive contro il sito vero (provale sul tuo cluster locale: [README](README.md)),
difetti di software di terzi senza un effetto su Limbas.

## Provare senza fare danni

Per provare, usa un'installazione locale (`make up-app`): il sito vero ha persone vere. Non leggere, cambiare o cancellare dati che non sono tuoi, e fermati appena hai la prova che il difetto esiste.

## Versioni

In esercizio gira il ramo `main`. Le correzioni si fanno su `develop` e arrivano in `main` con il rilascio.
