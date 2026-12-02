# Provera tajni i sadržaja repozitorijuma — 2. decembar 2026.

## Rezultat

U pregledanim fajlovima i dostupnoj Git istoriji **nisu pronađene stvarne
lozinke, API ključevi, privatni kriptografski ključevi, EA access/refresh tokeni
ili inspector URL ključevi**. Ovo je rezultat izvršenih provera, ne garancija
odsustva svake moguće vrste tajne ili privatnog podatka.

Provereni su:

- 129 trenutno praćenih fajlova i 49 neignorisanih lokalnih fajlova pripremljenih
  za eventualni commit (uključujući novi C# izvor i instalaciono uputstvo);
- lokalna istorija kroz sve dostupne reference: 51 commit;
- sveža `--mirror` kopija GitHub repozitorijuma: 44 commita; svi su prisutni i
  u pregledanoj lokalnoj istoriji;
- 3.588 istorijskih objekata sa putanjama kroz dodatnu proveru obrazaca;
- istorijski `files.zip`, raspakovan samo u memoriji za pregled, i sve tekstualne
  vrednosti istorijske `agent.sqlite3` baze;
- 13 stvarnih privatnih vrednosti iz lokalnih konfiguracija poređeno je u memoriji
  sa pregledanim sadržajem. Vrednosti nisu unesene u ovaj izveštaj niti poslate
  spoljnjem skener-servisu.

Gitleaks **8.30.1**, preuzet iz zvaničnog GitHub release-a uz proveru SHA-256,
prijavio je **0 nalaza** za lokalnu istoriju, trenutne kandidate za commit i
GitHub mirror. Generička dodatna regex pretraga označila je testne/sintetičke
vrednosti u `cloud/tests/`; nije našla poklapanje sa privatnim konfiguracijama.
PEM fajlovi pronađeni u starom virtualnom okruženju su CA sertifikati iz certifi,
ne privatni ključevi.

## Sadržaj koji ipak zahteva pažnju

| Putanja | Nalaz | Preporuka |
| --- | --- | --- |
| `.venv/` u staroj istoriji | Nekada su praćene biblioteke virtualnog okruženja. | Ne dodavati ponovo; eventualno ukloniti iz istorije u zasebnom, dogovorenom postupku. |
| `agent.sqlite3` u staroj istoriji | Baza sadrži definicije akcija i lokalno stanje; nisu pronađeni kredencijali. | Lokalna runtime baza ne pripada izvornom kodu; već je ignorisana. |
| `files.zip` u staroj istoriji | Arhiva Python izvora; nisu pronađeni kredencijali. | Redundantni lokalni paket ne treba ponovo verzionisati. |
| `templates/main_menu.png` | Vidi se naziv naloga i nivo. | Zadržati samo ako je to namerna javna demonstracija; neutralna demo slika je bolja za opšti repozitorijum. |
| `templates/resources.png` | Vidi se snimak količina resursa. | Nije tajna za pristup nalogu, ali jeste lični snimak; razmotriti neutralan primer. |

Slike koje služe prepoznavanju UI-ja nisu menjane jer su deo rada starijeg bota.
Istorija i postojeći commitovi nisu prepisivani. `.gitignore` sprečava buduće
slučajno dodavanje, ali ne uklanja sadržaj iz ranijih commitova.

## Dodata zaštita

Dopunjena je `.gitignore` zaštita za privatne ključeve/keystore fajlove,
`credentials.json`, lokalne AWS/SSH foldere, `external-inspector-url.txt`,
BepInEx/interop/runtime foldere i kompajlirane DLL/EXE/PDB fajlove.
Provereno je da `.env.example`, `bridge.example.json`, C# izvor, `.csproj`,
RPC katalog i dokumentacija i dalje mogu normalno da se verzionišu.

Privatni `.state/`, `.env`, baze, logovi i razvojni `work/` ostaju isključeni.
Detaljni lokalni izveštaji skenera nalaze se u ignorisanom
`work/security-audit/`; njihove vrednosti nisu objavljene na GitHub-u.

Pre sledećeg slanja pregledati `git diff --cached` i spisak konkretno dodatih
fajlova. Ako se naknadno pronađe stvarna objavljena tajna, prvo je opozvati ili
rotirati; samo brisanje fajla iz novog commita nije dovoljno.
