# Changelog

Formato: [Keep a Changelog](https://keepachangelog.com/it-IT/1.1.0/). Versioni: [SemVer](https://semver.org/lang/it/).

## [1.0.0] - 2026-12-10

Prima versione, scritta da zero (non deriva da MigraPC Professional).

### Aggiunto
- Salva: profilo utente, cartelle note (Desktop, Documenti, Immagini, Musica, Video, Download) con i percorsi reali
  (anche spostati o su OneDrive), preferiti di Chrome/Edge/Firefox, file PST e firme di Outlook, cartelle extra scelte a mano.
- Controllo del disco di destinazione: formato (FAT32 blocca i file oltre 4 GB, FAT/exFAT usano `/FFT`) e spazio libero.
- Copia con robocopy senza opzioni distruttive (mai `/MIR`, `/PURGE`, `/MOV`), esclusioni da `impostazioni.json`.
- Manifest `manifest.json`, log di robocopy e rapporto `.txt`/`.html` in ogni backup; cartella di backup sempre nuova.
- Verifica SHA-256 opzionale (a campione o completa).
- Ripristina: mappatura sulle cartelle note del nuovo PC, robocopy `/XC /XN /XO` (nessun file sovrascritto, nulla cancellato),
  anteprima esatta con `robocopy /L`, preferiti in `Segnalibri importati` con file HTML importabile.
- Wi-Fi opzionale (senza password) via `netsh`.
- Pulsante Annulla che ferma robocopy.
- Modalita' `--autotest <file>` per le schermate; `MigraPC.Tests.exe` con test di logica e copia reale su cartelle temporanee.
- `build.ps1`: compila con il `csc.exe` di Windows, lancia i test, firma opzionale (`-Thumbprint`), crea `dist\` con zip e SHA-256.
- Workflow GitHub Actions (`build.yml`): compila con csc.exe, testa, carica la cartella `dist`; firma SignPath preparata ma disattivata.
