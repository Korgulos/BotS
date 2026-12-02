# SWGoH + BepInEx + BotS: Windows i Linux

Uputstvo za kloniranje projekta, instalaciju BepInEx-a, izgradnju C# inspectora
i povezivanje sa Python bridge-om i web panelom. Komande se izvršavaju iz korena
repozitorijuma osim kada je drugačije navedeno.

## 1. Šta se instalira gde

```text
BotS/                                  GitHub repozitorijum
  inspector/                           naš C# dodatak i ugrađeni lokalni web UI
    Inspector.csproj
    open-inspector.py                  otvara privatnu lokalnu adresu inspectora
  cloud/swgoh_cloud/                    Python API, bridge i automatizacija
  cloud/swgoh_cloud/panel/              privatni panel i javna TB tabela
  cloud/tests/                         testovi Python dela
  cloud/.state/                        lokalni ključevi, red za slanje, baze (nije Git)
  work/                                SDK, venv i privremeni fajlovi (nije Git)

SWGoH/                                 folder instalirane igre; van Git-a
  SWGoH.exe
  GameAssembly.dll
  doorstop_config.ini
  winhttp.dll                          Doorstop proxy iz Windows BepInEx paketa
  dotnet/                              runtime isporučen uz BepInEx
  BepInEx/
    core/                              BepInEx i Il2CppInterop
    config/BepInEx.cfg
    unity-libs/                        Unity biblioteke za generator
    interop/                           biblioteke generisane iz tvoje igre
    plugins/SWGoH.ExternalInspector/
      SWGoH.ExternalInspector.dll       naš rezultat kompajliranja
    external-inspector-url.txt         privatna lokalna adresa, menja se pri startu
    LogOutput.log
```

Folder igre se ne stavlja u repozitorijum. C# projekat se vezuje za njega kroz
parametar **`GameBep`**. Bridge se vezuje kroz **`inspector_url_file`**.

Izvor za nove izmene inspectora je `inspector/`. Raniji lokalni razvojni folder
`work/external-inspector/` i paketi u `Documents/Codex/.../outputs/` nisu potrebni
za kloniranje i nisu automatski sinhronizovani sa ovim folderom.

## 2. Potrebni programi i verzije

- Instalirani SWGoH PC klijent i EA App. Prvo proveri da se igra normalno pokreće.
- Git: <https://git-scm.com/downloads>.
- Python **3.12**: <https://www.python.org/downloads/>. To je verzija korišćena za
  Python okruženje i testove ovog projekta.
- .NET SDK za kompajliranje: <https://dotnet.microsoft.com/download>.
  Projekat cilja `net6.0` zbog BepInEx runtime-a; postojeći build je rađen SDK-om
  8.0.426. SDK mora moći da obnovi .NET 6 targeting pack pri prvom buildu.
  Sam .NET Runtime nije dovoljan za komandu `dotnet build`.
- **BepInEx 6, Unity IL2CPP, Windows x64**:
  <https://builds.bepinex.dev/projects/bepinex_be>.

Za SWGoH.exe pod Wine-om takođe se koristi **Windows `Unity.IL2CPP-win-x64`**
paket. Linux BepInEx paket je namenjen nativnim Linux Unity izvršnim fajlovima.
Mono i BepInEx 5 paketi ne odgovaraju ovom C# dodatku.

Postojeća instalacija koristi BepInEx `6.0.0-be.791`. Verzija Unity-ja i tipovi
igre menjaju se ažuriranjima. Uspešno učitavanje jedne kombinacije nije garancija
za sve buduće verzije; nov paket prvo proveri kroz `LogOutput.log`. Projekat ne
isporučuje BepInEx/Unity DLL-ove niti postojeće lokalne zakrpe njegovog jezgra.

## 3. Kloniranje GitHub repozitorijuma

### Windows — PowerShell

```powershell
git clone https://github.com/Korgulos/BotS.git
Set-Location .\BotS
$Repo = (Get-Location).Path
$Game = 'C:\Program Files\EA Games\SWGoH'
$GameBep = Join-Path $Game 'BepInEx'
```

Promeni `$Game` ako je igra na drugom disku/folderu.

### Linux — Bash

```bash
git clone https://github.com/Korgulos/BotS.git
cd BotS
Repo="$PWD"
Game="$HOME/Games/ea-app/drive_c/Program Files/EA Games/SWGoH"
GameBep="$Game/BepInEx"
```

Promeni `$Game` prema svom Wine prefix-u. Linux komande u nastavku odnose se
na **Windows PC igru u Wine/Proton/Lutris/UMU okruženju**.

## 4. BepInEx na Windows-u

1. Zatvori SWGoH.
2. Preuzmi odgovarajući `BepInEx-Unity.IL2CPP-win-x64` ZIP sa zvanične stranice.
3. Raspakuj sadržaj ZIP-a direktno pored `SWGoH.exe`, bez dodatnog spoljnog foldera.
   Sačuvaj postojeću BepInEx instalaciju pre zamene ako već koristiš dodatke.
4. U `doorstop_config.ini` proveri:

   ```ini
   enabled = true
   target_assembly = BepInEx\core\BepInEx.Unity.IL2CPP.dll
   ```

   Ostala Doorstop/runtime podešavanja ostavi iz odgovarajućeg paketa.
5. Pokreni igru kroz prijavljenu EA aplikaciju. Prvi start može trajati duže zbog
   generisanja `BepInEx/interop/`. Sačekaj završetak i zatvori igru.
6. Pregledaj `BepInEx/LogOutput.log`. Pre izgradnje dodatka moraju postojati bar:
   `interop/UnityEngine.CoreModule.dll`, `interop/Assembly-CSharp.dll` i
   `interop/ProtoOutput.dll`.

Na običnom Windows-u nije potrebno Wine DLL override podešavanje.

## 5. BepInEx na Linux-u kroz Wine/Proton

Prvo uradi raspakivanje **istog Windows x64 paketa** kao u prethodnom odeljku.
Pokreći igru svojim postojećim Lutris/UMU/Proton runner-om i istim prefix-om
koji koristi EA App. Ne menjaj runner samo radi instalacije dodatka.

### DLL override

U Wine konfiguraciji tog prefix-a otvori **Libraries**, dodaj `winhttp` i postavi
**Native, then Builtin**. Ako launcher koristi key/value polja za environment:

| Key | Value |
| --- | --- |
| `WINEDLLOVERRIDES` | `winhttp=n,b` |

Ovo se odnosi na proxy `winhttp.dll` iz BepInEx paketa, pored `SWGoH.exe`.
Ako već imaš druge override vrednosti, dopuni ih umesto brisanja cele liste.

**Posebnost postojeće instalacije ovog projekta:** Doorstop `winhttp.dll` je
preimenovan u `version.dll` (sadržaj je isti kao iz be.791 paketa). Za takvu
instalaciju odgovarajući override je **`version=n,b`**. Naziv override-a prati
stvarni Doorstop DLL. Nemoj prepisivati neki drugi, već postojeći `version.dll`
bez provere da je upravo Doorstop proxy.

Ako pokretanje ide kroz EA App, override treba da važi i za proces igre koji
EA App pokrene. Per-shortcut promenljiva na odvojenom SWGoH unosu možda se ne
nasleđuje kada igru zapravo pokreće drugi launcher unos. Podešavanje u winecfg
za zajednički prefix obično izbegava tu zabunu.

Zatim pokreni igru i proveri generisanje interop biblioteka i log kao na Windows-u.
`run_bepinex.sh` iz nativnog Linux paketa nije ovaj način instalacije.

## 6. Izgradnja i instaliranje našeg C# dodatka

Ovaj korak dolazi **posle** uspešnog prvog BepInEx starta. Ne dodaj ručno
DLL-ove iz drugog računara ili druge verzije igre kao zamenu za interop.

### Windows — PowerShell

```powershell
dotnet build .\inspector\Inspector.csproj -c Release "-p:GameBep=$GameBep"
New-Item -ItemType Directory -Force "$GameBep\plugins\SWGoH.ExternalInspector" | Out-Null
Copy-Item .\inspector\bin\Release\net6.0\SWGoH.ExternalInspector.dll "$GameBep\plugins\SWGoH.ExternalInspector\SWGoH.ExternalInspector.dll"
```

### Linux — Bash

```bash
dotnet build inspector/Inspector.csproj -c Release "-p:GameBep=$GameBep"
mkdir -p "$GameBep/plugins/SWGoH.ExternalInspector"
cp inspector/bin/Release/net6.0/SWGoH.ExternalInspector.dll "$GameBep/plugins/SWGoH.ExternalInspector/SWGoH.ExternalInspector.dll"
```

Kopiranje DLL-a radi dok je igra ugašena. Kopira se samo naš plugin, ne svi
DLL-ovi iz `BepInEx/core` ili `interop`. Ako postoji prethodna verzija našeg DLL-a,
sačuvaj kopiju pre zamene. Za kompajliranje je potreban pristup internetu pri
prvom obnavljanju targeting pack-a; reference igre čitaju se lokalno.

Pokreni igru i proveri log:

```text
Loading [SWGoH External Inspector ...]
External inspector ready: http://127.0.0.1:18181/#...
Chainloader startup complete
```

### Otvaranje lokalnog inspectora

Windows:

```powershell
py -3.12 .\inspector\open-inspector.py --url-file "$GameBep\external-inspector-url.txt"
```

Linux:

```bash
python3 inspector/open-inspector.py --url-file "$GameBep/external-inspector-url.txt"
```

Posle podešavanja bridge konfiguracije može i bez argumenata:
`python3 inspector/open-inspector.py` / `py -3.12 .\inspector\open-inspector.py`.

Server je na `127.0.0.1:18181`. Puna adresa iz fajla sadrži privatni ključ koji
se menja pri startu igre. Otvaraj novu adresu nakon restarta; ne stavljaj je u
GitHub issue, screenshot ili javni link. Za gild postoji zasebna javna TB stranica.

## 7. Python bridge: povezivanje igre sa API-jem

Putanja prenosa je:

```text
SWGoH.exe → BepInEx plugin → localhost:18181 → Python bridge → HTTPS API → PostgreSQL
```

Samo za lokalni pregled inspectora ovaj korak nije potreban.

### Python okruženje na Windows-u

```powershell
py -3.12 -m venv .venv-cloud
.\.venv-cloud\Scripts\python.exe -m pip install -r .\cloud\requirements.txt
$env:PYTHONPATH = (Resolve-Path .\cloud).Path
```

### Python okruženje na Linux-u

Ova putanja odgovara i postojećem Linux game watcher-u:

```bash
python3.12 -m venv work/cloud-pg-venv
work/cloud-pg-venv/bin/python -m pip install -r cloud/requirements.txt
export PYTHONPATH="$Repo/cloud"
```

### Konfiguracija postojećeg naloga

Vlasnik API-ja izdaje **ingest ključ** za uređaj/source. Koristi svoj privatni
`cloud/.state/bridge.local.json`; `.example` fajl nije gotov nalog i nema ključ.
Ako već imaš taj fajl, sačuvaj svoje ključeve i promeni samo putanje za novi sistem.
Za drugi uređaj poželjno je izdati poseban source/ključ u okviru istog naloga.

Primer Windows JSON-a (sa pravim ingest ključem unetim samo lokalno):

```json
{
  "cloud_url": "https://YOUR-SERVICE.onrender.com",
  "ingest_token": "YOUR_PRIVATE_INGEST_TOKEN",
  "inspector_url_file": "C:/Program Files/EA Games/SWGoH/BepInEx/external-inspector-url.txt",
  "outbox_path": "cloud/.state/outbox.sqlite3",
  "interval_seconds": 5
}
```

Na Linux-u `inspector_url_file` mora biti stvarna apsolutna putanja, na primer
`/home/USER/Games/ea-app/drive_c/Program Files/EA Games/SWGoH/BepInEx/external-inspector-url.txt`.
JSON sam ne proširuje `$HOME` ili `~`. Windows putanje mogu koristiti `/` kao u
primeru; sa `\` u JSON-u moraš pisati `\\`.

Na Linux-u ograniči pristup konfiguraciji:

```bash
chmod 700 cloud/.state
chmod 600 cloud/.state/bridge.local.json
```

Na Windows-u drži konfiguraciju u svom korisničkom profilu sa odgovarajućim NTFS
pravima pristupa. Unix `chmod` nije zamena za Windows ACL pravila.

### Jedan probni prenos, pa stalni rad

Windows:

```powershell
.\.venv-cloud\Scripts\python.exe -m swgoh_cloud.bridge --config .\cloud\.state\bridge.local.json --once
.\.venv-cloud\Scripts\python.exe -m swgoh_cloud.bridge --config .\cloud\.state\bridge.local.json
```

Linux:

```bash
work/cloud-pg-venv/bin/python -m swgoh_cloud.bridge --config cloud/.state/bridge.local.json --once
work/cloud-pg-venv/bin/python -m swgoh_cloud.bridge --config cloud/.state/bridge.local.json
```

Pokreni iz korena BotS-a. Prazna lista pri prvom pokušaju ne dokazuje kvar:
prvo otvori gild, TB mapu/statistike ili prodavnicu u igri da se odgovori pojave.
Bridge čita novu lokalnu adresu pri svakom ciklusu i čuva neprosleđene podatke
u SQLite outbox-u kada API nije dostupan. Ingest ključ nije control ključ i ne
daje pravo na kupovinu. Ne uključuj opcione purchase/reward izvršioce kao deo
osnovne instalacije za pregled.

### Samo za NOVI sopstveni API: inicijalni enrollment

Ovo pravi novi nalog/alias i source; ne izvršavaj ponovo za postojeći nalog.
Potreban je administratorski token tvog API-ja. Ne deli ga članovima gilda.

Linux:

```bash
read -r -s -p 'Admin token: ' CLOUD_ADMIN_TOKEN
export CLOUD_ADMIN_TOKEN
work/cloud-pg-venv/bin/python -m swgoh_cloud.enroll --url https://YOUR-SERVICE.onrender.com --alias my-account --source linux-pc --inspector-url-file "$GameBep/external-inspector-url.txt"
unset CLOUD_ADMIN_TOKEN
```

Windows PowerShell:

```powershell
$AdminSecret = Read-Host 'Admin token' -AsSecureString
$env:CLOUD_ADMIN_TOKEN = [System.Net.NetworkCredential]::new('', $AdminSecret).Password
.\.venv-cloud\Scripts\python.exe -m swgoh_cloud.enroll --url https://YOUR-SERVICE.onrender.com --alias my-account --source windows-pc --inspector-url-file "$GameBep\external-inspector-url.txt"
Remove-Item Env:CLOUD_ADMIN_TOKEN
$AdminSecret.Dispose()
```

Enrollment čuva `reader.local.json` i `bridge.local.json`; vrednosti ključeva
se ne ispisuju. Za postojeći nalog novi source izdaje administrator preko
postojećeg account/source API-ja opisanog u `cloud/README.md`.

## 8. Automatsko pokretanje

### Linux: watcher za pokretanje igre

Nakon ručne provere bridge-a, probaj watcher:

```bash
work/cloud-pg-venv/bin/python cloud/watch-game.py --delay 20 --opener "$Repo/inspector/open-inspector.py" --config "$Repo/cloud/.state/bridge.local.json"
```

On prepoznaje SWGoH.exe, čeka 20 sekundi, pokreće bridge i otvara inspector kada
je lokalni server dostupan. Zaustavlja bridge kada se igra ugasi.

Za novu instalaciju primer systemd **user** jedinice je:

```ini
[Unit]
Description=SWGoH inspector and bridge watcher

[Service]
Type=simple
WorkingDirectory=/ABSOLUTE/PATH/BotS
ExecStart=/ABSOLUTE/PATH/BotS/work/cloud-pg-venv/bin/python /ABSOLUTE/PATH/BotS/cloud/watch-game.py --delay 20 --opener /ABSOLUTE/PATH/BotS/inspector/open-inspector.py --config /ABSOLUTE/PATH/BotS/cloud/.state/bridge.local.json
Restart=on-failure
RestartSec=10
UMask=0077

[Install]
WantedBy=default.target
```

Zameni putanje i sačuvaj u `~/.config/systemd/user/swgoh-inspector-bridge.service`.
Ako jedinica već postoji, prvo pregledaj postojeću konfiguraciju.

```bash
systemctl --user daemon-reload
systemctl --user enable --now swgoh-inspector-bridge.service
journalctl --user -u swgoh-inspector-bridge.service -n 30
```

Za start korisničkog manager-a pri boot-u i bez prijave koristi se
`loginctl enable-linger "$USER"`. Samo otvaranje browsera i dalje zahteva desktop
sesiju. Osnovni watcher može normalno početi i pri korisničkoj prijavi.

### Windows

Bridge pokrenut ručno radi dok je njegov terminal otvoren. Za automatsko
pokretanje koristi Task Scheduler sa okidačem **At log on**, programom svog
venv-a i radnim folderom BotS. Environment `PYTHONPATH` mora biti podešen i za
taj zadatak; privremena PowerShell promenljiva iz prethodnog terminala se ne
prenosi automatski u Task Scheduler. Za početak je ručno pokretanje najlakše za
proveru putanja i dozvola.

`cloud/watch-game.py`, systemd jedinice i postojeći `local_maintenance.py` koriste
Linux `/proc`/`fcntl` i nisu gotovi Windows servisi. Sam BepInEx plugin i ručni
bridge ne zavise od systemd-a. Satno preuzimanje nagrada i EA autorizacija su
posebne opcione funkcije, ne korak potreban za instalaciju inspectora.

## 9. Backend i web panel

Ako koristiš već postavljeni API, upiši njegov HTTPS URL u privatnu bridge
konfiguraciju. Za privatni panel otvori taj URL i lokalno učitaj svoj **read** ili
**control** konfiguracioni fajl. Read je za pregled, control i za dozvoljene akcije.

Postojeći projekat koristi:

- privatni panel: <https://swgoh-inspector-cloud.onrender.com/>;
- javnu TB tabelu: <https://swgoh-inspector-cloud.onrender.com/tb>.

Javna tabela ne zahteva token i ne dozvoljava slanje komandi igri. Samo otvaranje
panela ne osvežava podatke na SWGoH serveru.

Za sopstveni backend pogledaj `cloud/README.md` i `render.yaml`. Potrebni su
PostgreSQL URL i privatni `CLOUD_ADMIN_TOKEN`; API se pokreće ovako:

Windows:

```powershell
$env:PYTHONPATH = (Resolve-Path .\cloud).Path
.\.venv-cloud\Scripts\python.exe -m uvicorn swgoh_cloud.main:app --host 127.0.0.1 --port 18183
```

Linux:

```bash
PYTHONPATH=cloud work/cloud-pg-venv/bin/python -m uvicorn swgoh_cloud.main:app --host 127.0.0.1 --port 18183
```

Pre toga postavi `DATABASE_URL` i `CLOUD_ADMIN_TOKEN` privatno u environment.
Ova komanda sama ne instalira PostgreSQL. `.env` se ne učitava automatski samo zato
što fajl postoji. Lokalni HTTP URL `http://127.0.0.1:18183` dozvoljen je za probu;
za udaljeni bridge koristi HTTPS. Operativne beleške za postojeći lokalni
PostgreSQL/migracije su u `cloud/LOCAL_POSTGRES.md`, ako je taj lokalni modul prisutan.

## 10. GitHub: šta se čuva i kako se ažurira

**Verzionisati:** naš `inspector/` izvor, `cloud/` kod i primere bez tajni, testove,
`render.yaml` i dokumentaciju.

**Ne verzionisati:** folder igre, BepInEx/Unity DLL-ove, `interop/`, rezultate
`inspector/bin` i `obj`, venv/SDK, `.state/`, `.env`, baze, logove i URL fajl sa
lokalnim inspector ključem. `.gitignore` već pokriva lokalni state i build foldere.

Za preuzimanje novih promena pregledaj sopstvene izmene pre povlačenja:

```bash
git status
git pull --ff-only
```

Posle izmene C# koda ponovi build, zatvori igru, zameni plugin DLL i ponovo je
pokreni. `git pull` sam ne zamenjuje DLL u folderu igre i ne menja BepInEx.

Za slanje sopstvenih izmena:

```bash
git switch -c codex/my-change
git add inspector docs .gitignore README.md
git diff --cached
git commit -m "Describe the inspector change"
git push -u origin codex/my-change
```

Za tuđi fork zameni remote svojim repozitorijumom ili otvori pull request iz
svog fork-a. Nemoj koristiti `git add .` bez pregleda state-a i već praćenih tajni.
Ne objavljuj tuđi BepInEx paket kao sopstveni izvorni kod.

## 11. Najčešći problemi

| Simptom | Provera / sledeći korak |
| --- | --- |
| Nema BepInEx loga | Raspakovan pravi win-x64 IL2CPP paket pored exe-a; Doorstop enabled; na Wine-u odgovarajući DLL override i prefix. |
| 404 za Unity biblioteke | Proveri stvarnu Unity verziju u logu i zvaničnu listu biblioteka. Ne instaliraj nasumični CoreModule DLL. |
| `UnityEngine.CoreModule` nije pronađen | Proveri prethodnu grešku generatora/download-a; nedostajući CoreModule često je posledica neuspešne regeneracije. |
| Plugin se ne učitava | DLL u pravom plugins folderu; odgovarajuće BepInEx/interop biblioteke; prvi stvarni exception u logu. |
| Posle update-a `MissingMethod` / `MissingField` | Regeneracija interop-a i rebuild; možda prilagođavanje izvornog koda novim tipovima igre. |
| Inspector URL ne radi posle restarta | Ponovo otvori novu adresu iz `external-inspector-url.txt`; igra mora raditi. |
| Bridge `401` / `403` | Ispravan ingest ključ za izvor; read/control/admin nisu međusobno zamenljivi. |
| Nema novih TB podataka | U igri otvori gild, TB mapu i statistike; proveri bridge i poslednji datum snimka. |

### Konkretan slučaj Unity 6000.3.27f2

Na ranijoj instalaciji server nije imao `6000.3.27.zip`; privremeno je u
`BepInEx/config/BepInEx.cfg` postavljeno:

```ini
UnityBaseLibrariesSource = https://unity.bepinex.dev/libraries/6000.3.26.zip
```

Tada je regeneracija prošla i inspector se učitao. To nije opšta garancija da
susedna Unity verzija odgovara svakoj igri. Pre takve izmene sačuvaj konfiguraciju
i proveri dostupnost odgovarajuće verzije u zvaničnom repozitorijumu. Normalni
obrazac iz BepInEx paketa je `https://unity.bepinex.dev/libraries/{VERSION}.zip`.

## Zvanični izvori

- BepInEx IL2CPP instalacija: <https://docs.bepinex.dev/master/articles/user_guide/installation/unity_il2cpp.html>
- BepInEx pod Wine/Proton-om: <https://docs.bepinex.dev/articles/advanced/proton_wine.html>
- BepInEx build paketi: <https://builds.bepinex.dev/projects/bepinex_be>
- Unity managed biblioteke: <https://unity.bepinex.dev/libraries/>
- Ovaj repozitorijum: <https://github.com/Korgulos/BotS>
