<p align="center"><img src="docs/icon.png" alt="JellyClip" width="200"></p>

<p align="center"><a href="README.md">English</a> · <b>Italiano</b></p>

# JellyClip – clip temporanee dal player di Jellyfin

Plugin per Jellyfin **12.4.x** che crea clip di ciò che stai guardando, mentre lo guardi.

Il plugin usa la lingua impostata in Jellyfin: **italiano, inglese, spagnolo, francese, tedesco o portoghese**. Per le altre lingue usa l'inglese.

## Installazione

1. In Jellyfin apri **Dashboard → Plugin → Gestisci Archivi** e aggiungi un archivio chiamato `JellyClip` con questo indirizzo:

   ```
   https://github.com/exp018/Jellyclip/releases/latest/download/manifest.json
   ```
2. Torna in **Plugin**, scegli **Disponibile**, apri **JellyClip** e installalo.
3. Riavvia Jellyfin, poi ricarica la pagina del browser.

Jellyfin installa da solo le nuove versioni con la sua attività pianificata di aggiornamento dei plugin; riavvia il server per iniziare a usarle.

**L'avevi già installato a mano?** Elimina la vecchia cartella `JellyClip_<versione>` dalla cartella dei plugin, poi installalo dall'archivio.

<details>
<summary>Installazione manuale</summary>

1. Scarica `JellyClip_<versione>.zip` dalla pagina **Releases** ed estrai i file (`Jellyfin.Plugin.JellyClip.dll`, `meta.json`, `jellyclip.png`) in una cartella `JellyClip_<versione>` dentro la cartella dei plugin: di solito `/config/plugins/`, in alcune installazioni `/config/data/plugins/` (il percorso compare nel log di Jellyfin all'avvio). Elimina prima la cartella della versione precedente.
2. Riavvia Jellyfin (Dashboard → Riavvia, oppure `docker restart <container>`).
3. Dashboard → Plugin: deve comparire **JellyClip** come *Active*. Ricarica la pagina del browser.

</details>

Nessun file della web UI viene modificato: il plugin aggiunge lo script a `index.html` mentre viene servito.

## Come funziona

Mentre guardi un film o un episodio nel client web, nella barra del player ci sono tre pulsanti:

- **✂ Registra** (o tasto **C**): premi per iniziare, compare il badge **● REC 0:00**; premi di nuovo (o clicca il badge) per fermare.
- **⟲ 30 Salva gli ultimi secondi**: crea una clip con quello che hai appena visto, senza aver premuto REC prima. La durata (10–120 s) si sceglie nel pannello **Le mie clip**.
- **Le mie clip**: elenco delle clip, con l'avanzamento di quelle in preparazione. Tocca la miniatura per guardare la clip senza scaricarla; poi **Scarica**, **Condividi** (sul telefono) ed **Elimina**.

Il file scaricato è tuo, senza scadenza. La copia sul server viene eliminata **10 minuti** dopo la creazione.

## Ritocco prima della creazione

Dopo STOP o "ultimi secondi" si apre la finestra **Ritocca la clip**:

- fotogramma di inizio e di fine, con i pulsanti **−5 −1 +1 +5** secondi;
- **▶ Anteprima**: guarda il tratto scelto prima di creare la clip. È a bassa risoluzione, senza sottotitoli e mostra al massimo i primi 60 secondi; nel frattempo il film va in pausa;
- **formato**: MP4 a qualità piena, video **≤ 8 MB** (Discord), **≤ 16 MB** (WhatsApp), **≤ 25 MB**, oppure **GIF animata** (max 20 s, senza audio);
- **sottotitoli impressi**: viene proposta la traccia che stai usando nel player; puoi sceglierne un'altra o nessuna;
- **Non chiedere più**: crea subito con le stesse opzioni. Il ritocco si riattiva con la casella "Ritocca prima di creare" nel pannello.

Le scelte (formato, sottotitoli, durata degli ultimi secondi) vengono ricordate dal browser e valgono anche per il telecomando.

## Telecomando: clip da TV e app native

Le app per TV (Android TV, Fire TV) e l'app Android usano un player nativo, dove i pulsanti non possono comparire. Per queste c'è la pagina **telecomando**:

- apri `https://<tuo-server>/JellyClip/Remote` dal browser del telefono (oppure tocca l'icona ✂ in alto nel client web, accanto alla ricerca);
- la prima volta accedi a Jellyfin da quel browser: la pagina usa lo stesso login;
- compaiono i dispositivi che stanno riproducendo qualcosa con il tuo account: **REC** / **STOP** oppure **⟲ ultimi 30 s**;
- si apre lo stesso ritocco del player; poi **Scarica** o **Condividi** direttamente dal telefono.

Conviene aggiungere la pagina alla schermata Home del telefono. La posizione viene stimata dagli aggiornamenti inviati dall'app della TV, quindi inizio e fine possono essere spostati di uno o due secondi: il ritocco serve proprio a correggerli.

## Condivisione

Sui browser del telefono che supportano la condivisione di file (per esempio Chrome e Safari) il pulsante **Condividi** apre il menu di condivisione con il file già allegato (WhatsApp, Telegram...). La prima volta il file viene preparato: se il browser lo chiede, tocca di nuovo **Tocca per condividere**. Sui computer e nell'app Jellyfin il pulsante non compare: usa **Scarica**.

## Impostazioni (Dashboard → Plugin → JellyClip)

| Opzione | Default |
|---|---|
| Durata conservazione clip | 10 min |
| Durata massima registrazione (si ferma da sola) | 300 s |
| Clip attive massime per utente | 5 |
| Codifiche contemporanee massime | 2 |
| Altezza massima video | 1080 |
| Qualità CRF / preset x264 | 23 / veryfast |
| Usa l'accelerazione hardware di Jellyfin | sì |
| Converti HDR in SDR | sì |
| Permetti i sottotitoli impressi | sì |
| Utenti che possono creare clip | tutti |
| Solo chi ha il permesso di scaricare | no |
| GIF: durata massima / larghezza / fotogrammi al secondo | 20 s / 480 px / 12 |
| Copia stream senza ricodificare | no |
| Aggiungi automaticamente il pulsante al client web | sì |
| Scrivi la diagnostica nel log di Jellyfin | sì |

## Lingue

Pulsanti del player, ritocco, telecomando, impostazioni e messaggi di errore seguono la lingua di visualizzazione che ogni utente sceglie in Jellyfin (menu utente → Impostazioni → Schermo). Se è su Auto, vale la lingua del browser. Il telecomando usa la stessa impostazione; se si apre in un browser dove non è stata scelta una lingua, usa quella della pagina di Jellyfin da cui è stato aperto. I messaggi nel log sono sempre in inglese.

**Aggiungere o correggere una traduzione:** i testi sono in [`Jellyfin.Plugin.JellyClip/Web/lang`](Jellyfin.Plugin.JellyClip/Web/lang), un file JSON per lingua. Copia `en.json`, rinominalo con il codice della lingua (per esempio `nl.json`), traduci i valori e compila: non serve modificare il codice. Mantieni i segnaposto `{0}` e `{1}`. Le traduzioni sono state scritte con l'AI e non sono state controllate da madrelingua: le correzioni sono benvenute.

## Note

- Le clip video sono MP4 H.264 + AAC stereo, riproducibili ovunque. Viene usata la traccia audio che stai ascoltando.
- **Accelerazione hardware**: viene usato il codificatore impostato in Dashboard → Riproduzione → Transcodifica (Intel QSV, VA-API, NVENC, AMF, VideoToolbox). Se fallisce, la clip viene creata comunque con x264: nell'elenco compare "x264 (ripiego)" e il log di Jellyfin spiega il motivo. Le GIF usano sempre la CPU.
- **HDR**: i contenuti HDR10/HLG vengono convertiti in SDR. I Dolby Vision senza strato HDR10 (profilo 5) possono avere colori non corretti.
- **Sottotitoli**: si possono imprimere quelli testuali (SRT, ASS, interni o file esterni) e quelli a immagini interni (PGS, DVD). Non i sottotitoli a immagini in file esterni. Quelli a immagini non sono ancora stati provati con file reali.
- I formati "≤ N MB" mantengono la qualità normale e abbassano il bitrate solo quanto serve a restare sotto il limite.
- Le clip sopravvivono al riavvio di Jellyfin; una clip in preparazione durante il riavvio viene segnata come interrotta.
- Solo chi ha creato la clip (o un amministratore) può scaricarla. Il pulsante Scarica crea un link temporaneo valido 5 minuti: chi lo riceve in quel periodo può usarlo.
- Se durante la registrazione cambi contenuto o chiudi il player, la registrazione viene annullata.
- Le clip sono salvate nella cartella cache di Jellyfin (`<cache>/jellyclip`).
- **Diagnostica**: lo script scrive nel log di Jellyfin alcune righe "JellyClip client" a ogni avvio (al massimo 60 al minuto). Si può disattivare nelle impostazioni.
- **Permessi**: chi non può creare clip non vede i pulsanti, e il server rifiuta le sue richieste. Una modifica vale dalla ricarica della pagina. Le clip che aveva già creato restano disponibili fino alla scadenza.
- Il log di Jellyfin riporta quale utente crea ogni clip.

## API

- `POST /JellyClip/Clips`, corpo `{ ItemId, MediaSourceId?, AudioStreamIndex?, SubtitleStreamIndex?, StartSeconds, EndSeconds, Format? (mp4|small|gif), TargetSizeMb? }`
- `GET /JellyClip/Clips`: le clip dell'utente
- `GET /JellyClip/Clips/{id}`: scarica il file della clip (solo il proprietario o un admin)
- `GET /JellyClip/Clips/{id}/Thumbnail`: miniatura JPEG
- `POST /JellyClip/Clips/{id}/DownloadTicket`: link di download temporaneo (5 minuti) → `{ Url }`
- `GET /JellyClip/Download/{ticket}/{nomefile}`: scarica tramite il link temporaneo
- `DELETE /JellyClip/Clips/{id}`
- `GET /JellyClip/Items/{itemId}/Info`: durata, HDR e tracce di sottotitoli utilizzabili
- `GET /JellyClip/Items/{itemId}/Frame?t=secondi`: fotogramma JPEG (per il ritocco)
- `GET /JellyClip/Items/{itemId}/Preview?start=&end=`: piccolo MP4 del tratto scelto (primi 60 secondi)
- `GET /JellyClip/Remote`: pagina telecomando
- `GET /JellyClip/Remote/Sessions`: dispositivi dell'utente in riproduzione, con posizione stimata e stato REC
- `POST /JellyClip/Remote/Sessions/{sessionId}/Start` · `/Stop` · `/Cancel` · `/Last?seconds=30` (Stop e Last restituiscono la bozza da confermare con `POST /JellyClip/Clips`)

Tutte le chiamate richiedono l'autenticazione, tranne il download con ticket, la pagina telecomando, l'icona, gli script e la diagnostica (`ClientLog`). Gli errori hanno la forma `{ Error, ErrorCode, ErrorArgs }`: `Error` è in inglese, `ErrorCode` è la chiave del testo tradotto.

## Compilazione

```powershell
docker run --rm -v "${PWD}\Jellyfin.Plugin.JellyClip:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet publish -c Release -o /src/bin/publish
```

Il risultato è in `Jellyfin.Plugin.JellyClip/bin/publish`.

## Pubblicare una nuova versione

1. Aggiorna il numero di versione in `Jellyfin.Plugin.JellyClip.csproj` e in `meta.json` (insieme a `changelog`).
2. Crea e invia un tag con lo stesso numero, per esempio `v1.4.0.0`: GitHub Actions compila il plugin e pubblica nelle Releases lo zip e il catalogo aggiornato (`manifest.json`). I server Jellyfin che usano l'archivio trovano da soli la nuova versione.

## Realizzato con Claude

JellyClip è stato sviluppato con [Claude](https://claude.com/claude-code), l'assistente AI di Anthropic, che ha scritto la maggior parte del codice, delle traduzioni e della documentazione. Idee, direzione e prove sui dispositivi reali sono del proprietario della repo.

## Licenza

JellyClip è distribuito con licenza [GNU GPL v3](LICENSE).
