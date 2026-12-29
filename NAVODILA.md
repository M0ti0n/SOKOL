# SOKOL: navodila

## Kaj dela

SOKOL pozna **imena** vseh map in datotek v izbranih mapah na strežniku in jih najde takoj, ko tipkaš. Iščeš lahko v **brskalniku** (`http://streznik:8098`) na kateremkoli računalniku ali tablici, ali pa s programom za Windows, ki datoteke tudi odpira.

| Program | Kje | Kaj dela |
|---|---|---|
| `sokol.exe` | na strežniku Windows, na katerem so datoteke | teče v ozadju, pozna vse datoteke, ima stran za brskalnik in odgovarja na iskanja. Z njim iščeta tudi SOVA in DETEL. |
| `sokol-iskanje.exe` | na računalniku vsakega, ki išče | okno za iskanje, podobno programu Everything. Od strani v brskalniku se razlikuje po tem, da datoteko z dvojnim klikom **odpre**. |

- Novo, preimenovano ali izbrisano datoteko pozna v nekaj sekundah.
- Na strežniku datotek nikoli ne odpre, ne kopira in ne spremeni. Datoteko odpre šele okno na tvojem računalniku, s tvojimi pravicami.
- Na strežniku se zažene sam ob vsakem zagonu, tudi če se nihče ne prijavi.
- Išče datoteke na strežniku, ne tistih na tvojem računalniku.

Skritih datotek in imen, ki se začnejo z `~` ali piko, ni na seznamu.

Imaš strežnik z Linuxom? Namestitev nanj je v [NAVODILA-LINUX.md](NAVODILA-LINUX.md); okno na računalnikih je isto.

## Preden začneš

- Potrebuješ 64-bitni **Windows Server 2016 ali novejši** (2016, 2019, 2022, 2025; tudi brez namizja). Različico pokaže ukaz `winver` v meniju Start.
- `sokol.exe` mora teči **na strežniku, na katerem so datoteke**, ne na strežniku SOVE.
- Izberi mape. **Imena v njih bo videl vsak v omrežju podjetja**, zato ne izberi map, ki jih ne smejo videti vsi (na primer plače ali kadri).
- SOVE in DETELA za namestitev ne potrebuješ. Njun del vpišeš [pozneje pri njiju](#sova-detel-in-drugi-programi).

Vse ukaze na strežniku vpisuješ v **PowerShell kot skrbnik**: v meniju Start vpiši `PowerShell`, desno klikni *Windows PowerShell* in izberi *Zaženi kot skrbnik* (*Run as administrator*).

## Namestitev na strežnik

### 1. Prenesi program

Na strani repozitorija na GitHubu desno klikni *Releases*, izberi najnovejšo različico in pod *Assets* prenesi `sokol.zip`. V njej sta oba programa. Prijava ni potrebna.

Oznaka *Pre-release* pomeni, da je različica za preizkus. Najprej jo preizkusi po kontrolnem seznamu spodaj.

Pojdi v mapo s prenosi:

```powershell
cd $HOME\Downloads
```

V vrstici se pokaže pot, ki se konča z `Downloads`. Nato razpakiraj:

```powershell
Expand-Archive .\sokol.zip -DestinationPath .\sokol
```

Ne izpiše ničesar. Pojdi v novo mapo:

```powershell
cd .\sokol
```

### 2. Preveri, da je datoteka prava

Program ni podpisan, zato preveri njegov prstni odtis (SHA-256). Izračunaj ga:

```powershell
(Get-FileHash .\sokol.exe).Hash
```

Izpiše 64 črk in številk. V mapi je tudi `sokol-iskanje.exe`, ki ga potrebuješ pozneje. Zdaj pokaži še pravega:

```powershell
Get-Content .\sokol.exe.sha256
```

Začetek vrstice mora biti **enak** kot prej. Isti odtis piše tudi na strani različice na GitHubu. Če ni enak, datoteke ne zaženi in jo prenesi znova.

Windows si zapomni, da je datoteka z interneta. Ko si odtis preveril, oznako odstrani:

```powershell
Unblock-File .\sokol.exe
```

Ne izpiše ničesar.

**Če se Windows vseeno oglasi:**

- *Windows je zaščitil vaš računalnik* (SmartScreen) se pokaže, če program zaženeš z dvojnim klikom. Zapri okno in ga zaženi iz PowerShella, kot piše spodaj.
- Če Defender datoteko odstrani, **zaščite ne izklapljaj**. Preveri odtis. Če je pravi, je to lažni alarm: datoteko lahko pošlješ Microsoftu v pregled na `https://www.microsoft.com/wdsi/filesubmission`,
  in povej tistemu, ki SOKOLA vzdržuje.

### 3. Najprej samo preštej

Ta ukaz nič ne namesti in nič ne pošlje. Namesto `D:\Narocila` vpiši svojo mapo:

```powershell
.\sokol.exe check D:\Narocila
```

Čez nekaj časa se pokaže, koliko datotek in risb je in koliko časa je trajalo:

```
Pregledujem D:\Narocila ... (Ctrl+C prekine)
  datotek: 96.530, od tega risb: 48.211, map: 9.120, čas: 6.4 s
  Risbe po vrstah:
  .dwg         31.022
  .pdf         12.480
  ...
Nič ni bilo poslano in nič spremenjeno.
```

Preveri, ali so številke smiselne.

### 4. Namesti

```powershell
.\sokol.exe setup
```

Ne vpraša ničesar. Namesti se, se zažene in v požarnem zidu strežnika odpre ena vrata, in to samo za naslove krajevnega omrežja. Na koncu se pokaže:

```
Nameščeno. SOKOL se odslej zažene sam ob vsakem zagonu strežnika.
Zdaj odpri to stran v brskalniku na kateremkoli računalniku v omrežju in izberi mape:

  Naslov:  http://STREZNIK:8098/#nastavitve
  Koda:    K7PMQ-3XR9T
```

### 5. Izberi geslo in mape

To narediš v brskalniku, na strežniku ali na svojem računalniku:

1. Odpri **naslov**, ki ga je pokazal ukaz.
2. Vpiši **kodo** in izberi geslo za nastavitve. Za iskanje gesla ni.
3. Klikni **Dodaj mapo**, poišči mapo s klikanjem in klikni **Izberi to mapo**.
4. Preveri **pot do te mape na drugih računalnikih**, na primer `\\streznik\Narocila`. Po njej okno odpira datoteke. Če je mapa v skupni rabi, je pot že vpisana. Črka pogona (`N:\`) je prava samo, če jo imajo vsi enako.
5. Klikni **Shrani spremembe**. Ob mapi se čez nekaj časa pokaže **V redu** in število datotek.

**Če piše, da SOKOL mape ne sme videti**, stran pokaže tudi ukaz. Klikni *Kopiraj*, ga prilepi v PowerShell na strežniku in pritisni Enter; ukaz pove, kaj bo naredil, in Enter pomeni da. Storitev sme potem samo gledati imena map in datotek, vsebine ne more brati. Pri zelo veliki mapi lahko traja več minut; okna ne zapiraj.

Na isti strani je tudi ura nočnega pregleda. Nastavitve pozneje odpreš z zobnikom desno zgoraj.

### 6. Poglej stanje

Stanje vsake mape piše v nastavitvah na strani. Na strežniku ga pokaže tudi ukaz:

```powershell
& "C:\Program Files\Sokol\sokol.exe" status
```

Pokaže se na primer:

```
SOKOL 0.4.0 teče od 26. 12. 2026 ob 9:12:21 (pred 5 min)
Iskanje dela. Naslov: http://STREZNIK:8098   (v oknu SOKOL samo STREZNIK)

D:\Narocila  (kratko ime: narocila)
  datotek:                  96.530
  od tega risb:             48.211
  zadnja sprememba:         26. 12. 2026 ob 9:16:40 (pravkar)
  zadnji nočni pregled:     od zagona SOKOLA še ne
  map brez pravice branja:  0
  zadnja težava:            ni je bilo
```

Dobro je, če piše **Iskanje dela** in ni vrstice z besedo **NAPAKA**.

## Iskanje v brskalniku

Odpri `http://STREZNIK:8098` (z imenom ali številko svojega strežnika) in tipkaj. Stran si lahko shraniš med priljubljene. Besede, zavihki, stolpci in skrite datoteke delajo enako kot v oknu, opisanem spodaj. Razlike:

| Kaj | V brskalniku |
|---|---|
| dvojni klik ali Enter | **kopira pot**. V Raziskovalcu jo prilepi v naslovno vrstico in pritisni Enter. Stran sama datoteke ne sme odpreti; to zna okno. |
| desni klik (na tablici dotik) | kopiraj pot, pot do mape ali ime; ne pokaži več te vrste datotek |
| nov zavihek iskanja | gumb **+** na strani (Ctrl+T odpre zavihek brskalnika) |
| skrite datoteke, stolpci, nastavitve strežnika | klikni sokola levo zgoraj |

Vsak brskalnik si zapomni svoje zavihke, stolpce in skrite datoteke.

## SOVA, DETEL in drugi programi

SOVA in DETEL iščeta s SOKOLOM. V SOKOLU ni treba nastaviti ničesar:

1. V nastavitvah SOKOLA, pri **Drugi programi**, klikni *Kopiraj*. To je naslov, na primer `http://192.168.1.20:8098`.
2. Prilepi ga v nastavitvah SOVE ali DETELA. Polje za ključ pusti prazno.
3. SOVA vpraša, kje je mapa na njenem strežniku. Mapo prepozna po **kratkem imenu**, ki v SOKOLU piše ob mapi, na primer `narocila`. Če kratko ime spremeniš, ga popravi tudi tam.

## Varna povezava (https)

Brskalnik pri navadnem naslovu piše *Ni varno*, ker povezava ni šifrirana. Tako kot pri KOS, SOVI in DETELU to uredi en ukaz na strežniku:

```powershell
& "C:\Program Files\Sokol\sokol.exe" https
```

Certifikat naredi in hrani Windows na tem strežniku. Na koncu piše **https dela** in naslov, na primer `https://192.168.1.20:8446`. Navaden naslov dela naprej; SOVA, DETEL in okno ga lahko uporabljajo kot prej.

Certifikat velja samo za SOKOLA na tem strežniku. Računalniki, ki že zaupajo drugemu strežniku (na primer tistemu s SOVO), morajo temu zaupati posebej.

Računalnik z Windows, ki strežniku še ne zaupa, potrebuje enkrat ukaz, ki ga pokažeta `https` in stran (*Nastavitve*, *Varna povezava*). Zaženeš ga v PowerShellu na tistem računalniku in klikneš **Da**. Potem povsem zapri brskalnik in odpri naslov s `https`.

Če strežnik dobi drugo ime ali številko, zaženi ukaz še enkrat. Izklopiš ga tako, da na koncu dodaš `off`.

## Okno na računalnikih

Potrebuješ Windows 10 ali 11. Nameščati ni treba ničesar: `sokol-iskanje.exe` je ena sama majhna datoteka.

1. Datoteko `sokol-iskanje.exe` kopiraj na računalnik, na primer na namizje.
2. Zaženi jo z dvojnim klikom. Če se pokaže *Windows je zaščitil vaš računalnik*, program ni podpisan. Ko si prstni odtis preveril kot v koraku 2, klikni *Več informacij* in *Vseeno zaženi*. To je samo prvič.
3. Vpiši naslov strežnika (lahko ga kopiraš iz brskalnika) in klikni *V redu*. Okno si ga zapomni.

### Iskanje

Samo tipkaj. Brez besed pokaže datoteke, ki so bile zadnje spremenjene.

| Vpišeš | Najde |
|---|---|
| `n26-0001 prirobnica` | datoteke, ki imajo obe besedi v imenu ali v imenu mape, v poljubnem vrstnem redu |
| `plosca` | tudi `Plošča`: č, š, ž in velike črke niso pomembne |
| `16061002` | tudi `1606-10-02` |
| `"peskalni stroj"` | besedi skupaj |
| `nosilec !stari` | `nosilec`, a brez `stari` |
| `*.xlsx` | vse z imenom, ki se tako konča |
| `\\STREZNIK\Narocila\2026\…` | prilepljena cela pot, na primer iz pošte: točno to datoteko ali mapo |

Z gumbi desno od polja omejiš iskanje na mape, DWG in DXF, STEP, PDF, slike ali dokumente. V ozkem oknu je tam en sam gumb, ki odpre seznam.

### Skrite datoteke

Nekaterih datotek v oknu običajno nočeš videti. Na začetku so skrite varnostne kopije (`.bak`, `.sv$`) in začasne datoteke (`.tmp`, `.ac$`, `.dwl`, `.dwl2`). Okno jih ne izbriše, samo ne pokaže jih. Koliko jih je, piše spodaj: *Skritih: 3*.

| Kaj | Kako |
|---|---|
| pokaži skrite za to iskanje | spodaj klikni *Pokaži*. Ko vpišeš nekaj drugega, so spet skrite |
| skrij še eno vrsto datotek | desni klik na tako datoteko, *Ne pokaži več datotek .…*. Pri risbah (DWG, DXF, STEP, PDF) tega ni, da jih kdo ne skrije pomotoma |
| izberi, kaj je skrito | klikni sokola levo zgoraj, *Nastavitve…*, *Skrite datoteke* |

To velja samo za tvoj računalnik. Vsak si izbere svoje.

### Zavihki

Vsako iskanje ima lahko svoj zavihek, kot v brskalniku. Zavihek si zapomni besede, vrsto datotek, vrstni red in kaj je izbrano.

| Kaj | Kako |
|---|---|
| nov zavihek | klikni **+** ali pritisni Ctrl+T |
| pojdi na drug zavihek | klikni nanj ali pritisni Ctrl+Tab (nazaj Ctrl+Shift+Tab). Ctrl+1 do Ctrl+8 odpre zavihek s to številko, Ctrl+9 zadnjega |
| zapri zavihek | klikni **×** na zavihku, klikni ga s srednjo tipko miške ali pritisni Ctrl+W |
| znova odpri zaprti zavihek | Ctrl+Shift+T |
| podvoji zavihek ali zapri vse druge | desni klik na zavihek |
| premakni zavihek | primi ga z miško in ga povleci levo ali desno |
| ni prostora za vse zavihke | klikni puščico **⌄** desno od **+**: pokaže vse |

Zavihki so čisto na vrhu, v naslovni vrstici. Sokol levo od njih odpre meni z nastavitvami (tudi s tipko F10). Okno premakneš tako, da ga primeš za prazen prostor desno od zavihkov. Dvojni klik tja okno poveča čez ves zaslon ali ga vrne.

Če je odprtih več zavihkov, so po naslednjem zagonu okna spet tam. Če je odprt samo eden, se okno začne s praznim iskanjem.

### Stolpci

| Kaj | Kako |
|---|---|
| razvrsti gor ali dol | klikni naslov stolpca; še en klik obrne vrstni red. Puščica ▲ ali ▼ pokaže, kako je razvrščeno |
| pokaži ali skrij stolpec | desni klik na naslov kateregakoli stolpca, nato izberi *Mapa*, *Vrsta*, *Velikost* ali *Spremenjeno* |
| premakni stolpec | primi naslov z miško in ga povleci levo ali desno |
| spremeni širino | povleci rob med naslovoma |
| nazaj na začetni vrstni red datotek | desni klik na naslov, *Najboljše ujemanje najprej* |
| nazaj na začetne stolpce | desni klik na naslov, *Ponastavi stolpce* |

Okno si vse to zapomni. Stolpec *Ime* je vedno viden.

### Odpiranje

| Kaj | Kako |
|---|---|
| odpri v običajnem programu | dvojni klik ali Enter |
| odpri mapo, v kateri je | desni klik, *Odpri mapo*, ali Ctrl+Enter |
| kopiraj datoteko | Ctrl+C, nato Ctrl+V v mapi ali v e-pošti. Kjer gre samo besedilo, se prilepi pot |
| kopiraj pot | desni klik, *Kopiraj pot*, ali Ctrl+Shift+C |
| izberi več datotek | Ctrl+klik, Shift+klik ali Ctrl+A za vse prikazane |
| išči kopirano številko | Ctrl+V, tudi če si na seznamu |
| s tipkovnico iz polja na seznam | puščica dol ali Enter |
| nazaj v polje | Esc |

Datotek v oknu ne moreš izbrisati, preimenovati ali premakniti. To narediš v njihovi mapi (Ctrl+Enter).

Datoteka se odpre s **tvojimi** pravicami. Če je v Raziskovalcu ne smeš odpreti, je tudi tukaj ne moreš.

## Kontrolni seznam za pravi strežnik

- [ ] najprej `check`: število datotek je smiselno in strežnik medtem ni počasen
- [ ] `setup`, nato v brskalniku izberi geslo in mape: ob vsaki piše **V redu**
- [ ] v brskalniku na drugem računalniku poišči znano risbo
- [ ] na svojem računalniku zaženi `sokol-iskanje.exe` in poišči znano risbo
- [ ] dvojni klik jo odpre v AutoCAD-u ali GstarCAD-u
- [ ] shrani novo risbo na strežnik: v oknu se pokaže v nekaj sekundah
- [ ] preimenuj mapo **preizkusnega** naročila: njene datoteke so na novem mestu
- [ ] **znova zaženi strežnik, ne prijavi se in z računalnika poglej, ali iskanje spet dela**
- [ ] naslednje jutro: `status` pokaže nočni pregled
- [ ] v SOVI in DETELU najdeš znano risbo

Ponovnega zagona celega strežnika ni bilo mogoče preizkusiti vnaprej, zato je ta točka pomembna.

## Posodobitev

Prenesi novo datoteko in jo preveri kot v korakih 1 in 2. Če mapa `sokol` od prejšnjič še obstaja, jo prej izbriši. Nato:

```powershell
.\sokol.exe setup
```

Ne vpraša ničesar. Mape, ključ, geslo in druge nastavitve ostanejo. Na koncu piše **Posodobljeno**.

**Z različice 0.3.0:** vse, kar si takrat vpisal, ostane. Novo je samo geslo za nastavitve, zato ukaz pokaže še naslov in kodo. Odpri naslov in izberi geslo.

## Spreminjanje nastavitev

Vse je na strani v brskalniku, z zobnikom desno zgoraj: mape, nočni pregled in geslo. Velja takoj, storitve ni treba ustavljati.

Kdor je pozabil geslo, na strežniku zažene ta ukaz. Pokaže novo kodo, s katero na strani izbere novo geslo:

```powershell
& "C:\Program Files\Sokol\sokol.exe" password
```

Če odstraniš mapo, za katero je `allow` dal pravico, jo naslednji `setup` vzame nazaj.

Na računalnikih zapri okno in staro datoteko `sokol-iskanje.exe` zamenjaj z novo.

## Odstranitev

Najbolje iz mape s preneseno datoteko:

```powershell
.\sokol.exe uninstall
```

Vpraša, ali res, in ali izbriše tudi nastavitve, ključ in dnevnik. Vzame nazaj tudi pravico za branje, če jo je dal, in zapre vrata v požarnem zidu. Datotek se ne dotakne. Če prenesene datoteke nimaš več:

```powershell
& "C:\Program Files\Sokol\sokol.exe" uninstall
```

Tako ostane ena začasna datoteka v `C:\Windows\Temp`, ki jo Windows izbriše ob naslednjem zagonu strežnika.

V SOVI in DETELU potem pobriši naslov SOKOLA. Na računalnikih izbriši `sokol-iskanje.exe`.

## Kaj pomenijo sporočila

Na strežniku:

| Sporočilo | Kaj narediš |
|---|---|
| Vrata … že uporablja drug program | Za ukaz napiši drugo številko: `.\sokol.exe setup 8198`. Naslov strani je potem `http://STREZNIK:8198`. |
| Koda ni prava ali pa je že uporabljena | Koda velja za eno prijavo. Novo pokaže ukaz `password` (zgoraj). |
| Preveč napačnih poskusov | Po petih napačnih geslih je treba počakati eno minuto. |
| Ta ukaz potrebuje skrbniške pravice | PowerShell zaženi kot skrbnik. |
| Mape … ni | Preveri, ali je disk priključen in ali se mapa še tako imenuje. SOKOL si stari seznam zapomni. |
| Mapa … je prazna. To ne šteje kot izbrisane risbe | Najbrž je priključen napačen disk. Stari seznam ostane, dokler v mapi spet kaj ni. |
| SOKOL ne sme brati mape … | Nastavitve na strani pokažejo ukaz, ki to uredi. |
| map brez pravice branja: 3 | Toliko podmap storitev ne sme brati, zato njihovih datotek ni na seznamu. Če jih potrebuješ, zaženi ukaz, ki ga pokažejo nastavitve na strani. |
| Windows računu storitve ne dovoli prijave | Pravilnik v domeni prepoveduje prijavo storitev. Povej skrbniku domene; sporočilo pove, katero nastavitev potrebuje. |
| SOKOL NE TEČE | Počakaj eno minuto. Če še vedno ne teče, ga zaženi s spodnjim ukazom. |

```powershell
Start-Service Sokol
```

Ne izpiše ničesar. Potem spet poglej `status`.

V oknu na računalniku:

| Sporočilo | Kaj narediš |
|---|---|
| SOKOL ne odgovarja | Preveri omrežje in naslov v nastavitvah (gumb *Nastavitve…* v oknu). Na strežniku poglej `status`. Okno poskuša naprej samo. |
| Vse najdeno je skrito | Datoteke so, a jih ne kažeš. Spodaj klikni *Pokaži*. |
| Na tem naslovu odgovarja nekaj, kar ni SOKOL | Naslov ali številka za dvopičjem nista prava. |
| Tega ne morem odpreti | Poskusi isto mapo odpreti v Raziskovalcu. Če ne gre niti tam, nimaš pravice ali povezave. Če gre, je pot do mape v SOKOLU napačna: popravi jo v nastavitvah strežnika. |
| Strežnik ne ve, kako se ta mapa odpre | V nastavitvah strežnika vpiši pot do mape na drugih računalnikih. |
| To je program, ne dokument | Datoteka se ob odpiranju zažene. Potrdi samo, če jo poznaš. |
| Strežnik pravi, da je mapa zdaj tukaj | Skrbnik je spremenil pot. Če tega ni storil, klikni *Ne* in mu povej. |

## Dnevnik

Dnevnik je v mapi `C:\ProgramData\Sokol\log`. Zadnjih 30 vrstic pokaže:

```powershell
Get-Content C:\ProgramData\Sokol\log\sokol.log -Tail 30 -Encoding UTF8
```

Ključa v dnevniku ni. Zagoni, ustavitve in resne težave so tudi v *Event Viewer* pod *Windows Logs*, *Application*, z imenom `Sokol`.
