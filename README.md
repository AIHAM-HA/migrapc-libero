# MigraPC Libero

Programma per Windows che copia **i dati di un utente** dal PC vecchio al PC nuovo, passando da un disco esterno.
Uso personale del tecnico, open source (MIT).

> Copia solo DATI. Non copia programmi, registro di Windows, servizi, licenze o password. Non usa Internet.
> Per questo gli antivirus non hanno motivo di allarmarsi.

## Cosa fa

1. **Salva** (PC vecchio -> disco esterno)
   - scegli l'utente (`C:\Users\...`) e le cartelle con la loro dimensione: Desktop, Documenti, Immagini, Musica, Video, Download
     (percorsi reali, anche se spostati o su OneDrive);
   - preferiti di Chrome, Edge (file `Bookmarks`) e Firefox (`places.sqlite`, solo a Firefox chiuso), con in piu' un file `.html` importabile;
   - posta di Outlook: file `.pst` (si avvisa se Outlook e' aperto) e firme;
   - cartelle extra scelte a mano;
   - reti Wi-Fi (opzionale, spento di default): si salvano i profili **senza password** (`netsh wlan export profile` senza `key=clear`).
   - controllo del disco: formato (FAT32 non accetta file oltre 4 GB: il salvataggio si blocca e te lo dice; FAT/exFAT usano la tolleranza di 2 s) e spazio libero.
   - anteprima prima di copiare: cartelle, file, GB, tempo stimato, avvisi.
2. **Ripristina** (disco esterno -> PC nuovo)
   - legge il manifest, scegli l'utente di destinazione, ogni cartella va nella cartella nota corrispondente del nuovo PC (puoi cambiarla);
   - **non sovrascrive e non cancella nulla**: i file che esistono gia' restano com'e';
   - anteprima esatta (quanti file nuovi, quanti gia' presenti);
   - preferiti in `Desktop\Segnalibri importati` con `ISTRUZIONI.txt` (i profili dei browser non vengono toccati).
3. **Apri un backup**: riassunto e rapporto di un backup esistente.
4. Alla fine un rapporto (`rapporto.txt` / `rapporto.html`) nella cartella del backup.

Il backup finisce in `<disco>\MigraPC\<NomePC>_<utente>_<data>\` (se esiste gia', `_2`, `_3`...: una cartella esistente non viene mai riusata):

```
manifest.json     cartelle, numero file, byte, data, PC, versione dell'app, esito
rapporto.txt/.html
log\              log di robocopy (UTF-16) per ogni voce
dati\Desktop\ ... i file copiati
```

## Garanzie (e come sono verificate)

| Garanzia | Come |
|---|---|
| Nessun file originale viene spostato, modificato o cancellato | robocopy senza `/MOV`, `/MIR`, `/PURGE`; il codice rifiuta quelle opzioni (`RobocopyArgs.AssertSafe`); test con confronto SHA-256 prima/dopo |
| Il ripristino non sovrascrive | `/XC /XN /XO`; test con file locali piu' vecchi, piu' nuovi e "cambiati": restano identici; seconda esecuzione = 0 file copiati |
| Un backup non ne copre un altro | cartella sempre nuova; test |
| Un manifest manomesso non scrive fuori dal backup | percorsi relativi controllati (`..`, percorsi assoluti rifiutati); test |
| Esiti di robocopy letti bene | codici 0-7 = ok, 8 o piu' = errore (maschera di bit); riepilogo letto in modo indipendente dalla lingua |

Programmi esterni lanciati: **solo** `robocopy.exe` e, se attivi il Wi-Fi, `netsh.exe` (percorsi assoluti in `System32`).
Nessuna rete, nessuna scrittura nel registro, nessun servizio o attivita' pianificata, nessuna PowerShell.
(La lettura delle cartelle note usa l'API di Windows `SHGetKnownFolderPath`.)

## Requisiti

- Windows 10 (1903 o piu' recente) o Windows 11, con .NET Framework 4.8 (gia' incluso).
- Un solo file: `MigraPC.exe` (portatile, gira da chiavetta). Non richiede amministratore (`asInvoker`).
  Per salvare i file di altri utenti servono i permessi su quelle cartelle (di solito: amministratore).

## Uso

1. Sul PC vecchio: `MigraPC.exe` > **Salva** > scegli l'utente > controlla l'elenco > **Scegli disco o cartella** > **Anteprima e avvio**.
2. Sul PC nuovo: `MigraPC.exe` > **Ripristina** > scegli il disco > scegli l'utente > **Controlla cosa verra' copiato** > **Anteprima e avvio**.

Consigli: chiudi Outlook e i browser prima di salvare; usa un disco NTFS (e BitLocker To Go: i file nel backup sono **in chiaro**).

## Impostazioni

`impostazioni.json` accanto a `MigraPC.exe` (se manca si usano i valori predefiniti; il programma non lo crea da solo, lo scrive solo il pulsante *Salva* delle Impostazioni):
cartelle e file esclusi (predefiniti: `$RECYCLE.BIN`, `System Volume Information`, `Thumbs.db`, `desktop.ini`, `~$*`, `*.tmp`), thread (8), verifica, saltare i file OneDrive solo online, Wi-Fi, velocita' per la stima.

## Costruire dal sorgente

Servono solo Windows 10/11 e PowerShell. **Niente .NET SDK, NuGet o MSBuild**: si usa il compilatore C# 5 del .NET Framework
(`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1            # compila, testa, crea dist\
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Thumbprint <impronta-certificato>   # in piu' firma con signtool (se presente)
```

`build.ps1` fa, in ordine: compila `MigraPC.exe` (con manifest, icona e versione) e `MigraPC.Tests.exe` -> lancia i test
(inclusa una copia reale salva -> ripristina in cartelle temporanee) -> lancia `MigraPC.exe --autotest` (apre ogni schermata
senza mostrarla e la disegna su una bitmap) -> firma (opzionale) -> `dist\` con `MigraPC.exe`, `MigraPC-Libero-<versione>.zip`, `SHA256SUMS.txt`.
Se un test fallisce, `dist\` non viene creata. La versione e' in `version.txt`.

Solo i test: `bin\MigraPC.Tests.exe`. Autotest con immagini delle schermate: `bin\MigraPC.exe --autotest esito.txt --png cartella`.

```
src\Core\   logica senza interfaccia (robocopy, manifest, dischi, cartelle, verifica, rapporto, motore di salvataggio e ripristino)
src\UI\     WinForms scritto a mano (niente designer)
src\Program.cs
tests\      test console (nessun framework esterno)
tools\      generatore dell'icona
```

## Antivirus e firma

Il programma non e' firmato finche' non gli passi un certificato (`-Thumbprint`). Un exe non firmato e senza reputazione puo' essere
bloccato da Smart App Control o da regole aziendali: in quel caso usa una build firmata, **non** disattivare le protezioni del cliente.
Controlla sempre l'hash: `Get-FileHash MigraPC.exe -Algorithm SHA256` e confrontalo con `SHA256SUMS.txt`.

## Limiti noti

- Tema scuro non incluso (si evita di leggere il registro). Nessuna scalatura automatica al cambio di monitor con DPI diverso.
- File OneDrive "solo online": con l'impostazione predefinita non vengono copiati (`/XA:O`) e il rapporto lo dice. I file "da richiamare"
  (segnaposto OneDrive) invece vengono scaricati durante la copia; non e' garantito che `/XA:O` li riconosca tutti. Prima di salvare scegli in OneDrive "Mantieni sempre su questo dispositivo".
- Collegamenti (junction) non seguiti (`/XJ`): se i Documenti sono una junction verso un altro disco, quei file non vengono copiati; il rapporto elenca i collegamenti saltati.
- Il ripristino non si verifica con SHA-256 (i file gia' presenti darebbero falsi allarmi). La verifica SHA-256 e' disponibile in salvataggio.
- Se annulli, l'ultimo file in copia puo' restare incompleto: il rapporto lo elenca. Niente viene cancellato automaticamente.
- Le password (Wi-Fi, browser, Outlook) non vengono copiate: vanno reinserite.
- Windows 7/8.1 non supportati.
- La firma con `signtool` e il server di marca temporale non sono stati provati (su questa macchina manca il Windows SDK): script scritto, non verificato.

## Integrazione continua

Il file `.github/workflows/build.yml`: su `windows-latest` controlla che ci sia il `csc.exe` del .NET Framework 4.8 (se manca il job fallisce con un messaggio chiaro), lancia `build.ps1` (compilazione, test, autotest) e carica `dist\` come artifact. Il job `sign` (SignPath) e' pronto ma **disattivato** (`if: false`): i commenti nel file spiegano cosa serve per attivarlo. Il workflow non e' stato eseguito su GitHub (non e' stato fatto alcun push).

## Licenza

MIT, copyright (c) 2026 Aiham. Vedi `LICENSE`.

## Firma del codice e privacy

Vedi [CODE_SIGNING.md](CODE_SIGNING.md). Il programma non usa internet e non invia dati a nessuno.
