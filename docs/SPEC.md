# MigraPC Libero - specifica v1 (solo dati, uso personale, open source MIT)

Scopo: il tecnico copia i DATI di un utente dal PC vecchio al PC nuovo. Niente programmi, niente registro, niente servizi, niente lettura di password: cosi' gli antivirus non hanno motivo di allarmarsi.

## Vincoli tecnici
- C# 5, .NET Framework 4.8 (gia' presente su Win10 1903+ e Win11), compilato con csc.exe di Windows
  (C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe). NIENTE .NET SDK, NuGet, MSBuild, ILSpy.
- Un solo MigraPC.exe portatile (gira da chiavetta), AnyCPU senza Prefer32Bit, manifest asInvoker,
  DPI aware (PerMonitorV2), supportedOS Win10/11. Version info compilata (AssemblyVersion/FileVersion/Company/Product/Copyright).
- Nessuna connessione di rete, nessuna telemetria, nessuna scrittura nel registro, nessun servizio/attivita' pianificata,
  nessun processo nascosto, nessuna PowerShell lanciata. Unici programmi esterni: robocopy.exe (e netsh solo per Wi-Fi, opzionale).

## Funzioni
1. SALVA (PC vecchio -> disco esterno)
   - Scegli profilo utente (C:\Users\*), elenco cartelle con dimensione: Desktop, Documenti, Immagini, Musica, Video, Download,
     Preferiti/segnalibri browser (solo file Bookmarks di Chrome/Edge, places.sqlite di Firefox chiuso), file PST di Outlook
     (cerca in Documenti\File di Outlook e AppData\Local\Microsoft\Outlook, avvisa se Outlook aperto), firme Outlook,
     cartelle extra scelte a mano. Usa i percorsi reali delle Known Folders (anche se spostate o su OneDrive).
   - Controllo disco destinazione: formato (FAT32: avvisa e blocca file >4GB; exFAT/FAT: aggiunge /FFT), spazio libero vs totale.
   - Robocopy: /E /COPY:DAT /DCOPY:T /R:2 /W:2 /MT:8 /XJ /NP /UNILOG+, esclusioni dal file impostazioni. MAI /MIR, /PURGE, /MOV.
   - Scrive nella destinazione: <Disco>\MigraPC\<NomePC>_<utente>_<data>\ con manifest.json (cartelle, numero file, byte, data,
     PC, versione app) e log. Verifica opzionale SHA256 a campione o completa.
   - Wi-Fi (opzionale, spento di default): netsh wlan export profile folder=... (SENZA key=clear; avvisa che le password
     Wi-Fi non vengono copiate).
2. RIPRISTINA (disco esterno -> PC nuovo)
   - Legge manifest, scegli utente di destinazione, mappa ogni cartella alla Known Folder del nuovo PC.
   - Robocopy senza sovrascrivere: /E /XC /XN /XO (i file esistenti restano). Mai cancellare nulla.
   - Segnalibri: copia in una cartella "Segnalibri importati" sul Desktop con istruzioni (non sovrascrive profili browser).
   - Wi-Fi: netsh wlan add profile per ogni xml.
3. RAPPORTO: alla fine pagina riassunto (copiati, saltati, errori) + rapporto .txt/.html nella cartella di backup.
4. Anteprima: prima di copiare mostra cosa fara' (cartelle, GB, tempo stimato). Pulsante Annulla che ferma robocopy pulito.

## Interfaccia
WinForms in codice (niente designer), italiano semplice, grande e chiara: 3 pulsanti in home (Salva, Ripristina, Apri un backup),
barra di avanzamento, log leggibile. Tema chiaro/scuro di sistema se facile. Icona propria (generata, .ico).

## Qualita'
- Core separato dalla UI (MigraPC.Core compilato nello stesso exe o come sorgenti condivisi) per i test.
- Test console (MigraPC.Tests.exe) su: costruzione argomenti robocopy, esclusioni, controllo formato/spazio, manifest,
  mappatura cartelle, interpretazione codici di uscita robocopy (0-7 ok, >=8 errore). Copia reale su cartelle temporanee.
- Modalita' --autotest <file> che apre ogni schermata senza mostrarla e scrive l'esito.
- build.ps1: compila app + test, lancia i test, se passato -Thumbprint firma con signtool (timestamp RFC3161), crea dist\ con zip e SHA256.
- README.md italiano, LICENSE (MIT), CHANGELOG.md, .gitignore.
