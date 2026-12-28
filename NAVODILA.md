# SOKOL: navodila

## Kaj dela

SOKOL pozna **imena** vseh map in datotek v izbranih mapah na strežniku in jih najde takoj, ko tipkaš. Ima dva dela:

| Program | Kje | Kaj dela |
|---|---|---|
| `sokol.exe` | na strežniku Windows, na katerem so datoteke | teče v ozadju, pozna vse datoteke in odgovarja na iskanja. Imena risb sproti sporoča tudi SOVI, če jo imaš. |
| `sokol-iskanje.exe` | na računalniku vsakega, ki išče | okno za iskanje, podobno programu Everything |

- Novo, preimenovano ali izbrisano datoteko pozna v nekaj sekundah.
- Na strežniku datotek nikoli ne odpre, ne kopira in ne spremeni. Datoteko odpre šele okno na tvojem računalniku, s tvojimi pravicami.
- Na strežniku se zažene sam ob vsakem zagonu, tudi če se nihče ne prijavi.
- Išče datoteke na strežniku, ne tistih na tvojem računalniku.

Skritih datotek in imen, ki se začnejo z `~` ali piko, ni na seznamu.

SOVA dobi samo risbe: DWG, DXF, STEP in STP iz vseh izbranih map, PDF in slike pa **samo iz map `RISBE`**.

Imaš strežnik z Linuxom? Namestitev nanj je v [NAVODILA-LINUX.md](NAVODILA-LINUX.md); okno na računalnikih je isto.

## Preden začneš

- Potrebuješ 64-bitni **Windows Server 2016 ali novejši** (2016, 2019, 2022, 2025; tudi brez namizja). Različico pokaže ukaz `winver` v meniju Start.
- `sokol.exe` mora teči **na strežniku, na katerem so datoteke**, ne na strežniku SOVE.
- Izberi mape. **Imena v njih bo videl vsak v omrežju podjetja**, zato ne izberi map, ki jih ne smejo videti vsi (na primer plače ali kadri).
- SOVE ne potrebuješ takoj. Ko bo imela svoj del za SOKOLA, dodaš njen naslov in ključ, ki se začne s `sova_`.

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

Vpraša te po vrsti (če je v oglatih oklepajih predlog, ga sprejmeš z Enter):

| Vprašanje | Kaj vpišeš |
|---|---|
| Vklopim iskanje? | Enter za da |
| Vrata | Enter za `8098` |
| Naslov SOVE | Enter, če SOVE še ne uporabljaš, sicer na primer `http://192.168.1.10:8095` |
| Ključ iz SOVE | samo s SOVO: ključ `sova_…`. Med pisanjem se ne vidi nič, tudi zvezdic ni. Prilepiš ga z desnim klikom. |
| Mapa | pot na tem strežniku, na primer `D:\Narocila` |
| Kratko ime te mape za SOVO | samo s SOVO, na primer `narocila`. Isto ime potrebuje skrbnik v SOVI. |
| Pot do te mape na drugih računalnikih | kako to mapo odpreš na svojem računalniku, na primer `\\streznik\Narocila` ali `N:\`. Če je predlog pravi, pritisni Enter. |
| Še ena mapa | Enter, če je to vse |
| SOVA dobi slike in PDF samo iz map s tem imenom | samo s SOVO: Enter za `RISBE` |
| Ura nočnega pregleda | Enter za `02:00` |

**Pot na drugih računalnikih je pomembna:** po njej okno odpira datoteke. Črka pogona (`N:\`) je prava samo, če jo imajo vsi enako.

Potem se SOKOL namesti in zažene. V požarnem zidu strežnika odpre ena vrata, in to samo za naslove krajevnega omrežja.

**Če storitev mape ne sme brati**, pokaže ukaz in vpraša, ali ga izvede. Vpiši `d` in Enter. Ukaz storitvi dovoli samo gledati imena map in datotek, vsebine ne more brati. Pri zelo veliki mapi lahko
traja več minut; okna ne zapiraj.

Na koncu piše **Nameščeno** in pod tem je stanje.

### 5. Poglej stanje

```powershell
& "C:\Program Files\Sokol\sokol.exe" status
```

Pokaže se na primer:

```
SOKOL 0.3.0 teče od 26. 12. 2026 ob 9:12:21 (pred 5 min)
Iskanje dela. Naslov za okno SOKOL: STREZNIK

D:\Narocila  (kratko ime: narocila)
  datotek:                  96.530
  od tega risb:             48.211
  zadnja sprememba:         26. 12. 2026 ob 9:16:40 (pravkar)
  zadnji nočni pregled:     od zagona SOKOLA še ne
  map brez pravice branja:  0
  zadnja težava:            ni je bilo
```

Dobro je, če piše **Iskanje dela** in ni vrstice z besedo **NAPAKA**. S SOVO je tu še zadnji stik z njo; star mora biti manj kot dve minuti.

Zapiši si **naslov za okno SOKOL**.

## Okno na računalnikih

Potrebuješ Windows 10 ali 11. Nameščati ni treba ničesar: `sokol-iskanje.exe` je ena sama majhna datoteka.

1. Datoteko `sokol-iskanje.exe` kopiraj na računalnik, na primer na namizje.
2. Zaženi jo z dvojnim klikom. Če se pokaže *Windows je zaščitil vaš računalnik*, program ni podpisan. Ko si prstni odtis preveril kot v koraku 2, klikni *Več informacij* in *Vseeno zaženi*. To je samo prvič.
3. Vpiši naslov strežnika, ki si ga zapisal, in klikni *V redu*. Okno si ga zapomni.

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
- [ ] `setup`, nato `status`: brez napak
- [ ] na svojem računalniku zaženi `sokol-iskanje.exe` in poišči znano risbo
- [ ] dvojni klik jo odpre v AutoCAD-u ali GstarCAD-u
- [ ] shrani novo risbo na strežnik: v oknu se pokaže v nekaj sekundah
- [ ] preimenuj mapo **preizkusnega** naročila: njene datoteke so na novem mestu
- [ ] **znova zaženi strežnik, ne prijavi se in z računalnika poglej, ali iskanje spet dela**
- [ ] naslednje jutro: `status` pokaže nočni pregled
- [ ] ko ima SOVA svoj del: v SOVI najdeš risbo; izklopi in vklopi strežnik SOVE, SOKOL se poveže sam (lahko traja do 5 minut)

Ponovnega zagona celega strežnika ni bilo mogoče preizkusiti vnaprej, zato je ta točka pomembna.

## Posodobitev

Prenesi novo datoteko in jo preveri kot v korakih 1 in 2. Če mapa `sokol` od prejšnjič še obstaja, jo prej izbriši. Nato:

```powershell
.\sokol.exe setup
```

Pri vsakem vprašanju pritisni Enter: stare nastavitve in ključ ostanejo. SOKOL ustavi storitev, zamenja program in jo spet zažene. Enako spremeniš nastavitve: pri tistem vprašanju vpišeš novo vrednost.
Mapo s seznama odstraniš tako, da namesto nje vpišeš `-`. Enako odstraniš naslov SOVE.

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

V SOVI potem prekliči ključ. Na računalnikih izbriši `sokol-iskanje.exe`.

## Kaj pomenijo sporočila

Na strežniku:

| Sporočilo | Kaj narediš |
|---|---|
| Vrata … že uporablja drug program | Zaženi `setup` in vpiši drugo številko, na primer `8198`. V oknih potem vpiši naslov z njo: `STREZNIK:8198`. |
| Ta ukaz potrebuje skrbniške pravice | PowerShell zaženi kot skrbnik. |
| SOVA ne odgovarja na … | Preveri, ali strežnik SOVE deluje in ali je naslov pravi. SOKOL poskuša sam naprej in pošlje vse, kar se je medtem spremenilo. |
| SOVA ne sprejme ključa | Ključ je napačen ali preklican. V SOVI naredi novega in zaženi `setup`. |
| SOVA na … še ne pozna SOKOLA | SOVA še nima svojega dela. Posodobi SOVO; SOKOLU ni treba storiti ničesar. |
| Na … odgovarja nekaj, kar ni SOVA | Naslov ali vrata (številka za dvopičjem) niso prava. Zaženi `setup`. |
| Potrdilo (certifikat) SOVE ni zaupanja vredno | Velja za `https`. Strežnik Windows mora zaupati potrdilu SOVE. SOKOL ga namenoma ne preskoči. |
| Mape … ni | Preveri, ali je disk priključen in ali se mapa še tako imenuje. Stari seznam v SOVI ostane. |
| Mapa … je prazna. To ne šteje kot izbrisane risbe | Najbrž je priključen napačen disk. Stari seznam v SOVI ostane, dokler v mapi spet kaj ni. |
| SOKOL ne sme brati mape … | Zaženi `setup`, ki ponudi pravico. |
| map brez pravice branja: 3 | Toliko podmap storitev ne sme brati, zato njihovih datotek ni na seznamu. Če jih potrebuješ, daj storitvi `NT SERVICE\Sokol` pravico za branje teh map. |
| SOVA je zavrnila sporočilo | Napaka v programu. Pošlji dnevnik tistemu, ki SOKOLA vzdržuje. |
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
| Tega ne morem odpreti | Poskusi isto mapo odpreti v Raziskovalcu. Če ne gre niti tam, nimaš pravice ali povezave. Če gre, je pot do mape v SOKOLU napačna: na strežniku zaženi `setup`. |
| Strežnik ne ve, kako se ta mapa odpre | Na strežniku zaženi `setup` in vpiši pot do mape na drugih računalnikih. |
| To je program, ne dokument | Datoteka se ob odpiranju zažene. Potrdi samo, če jo poznaš. |
| Strežnik pravi, da je mapa zdaj tukaj | Skrbnik je spremenil pot. Če tega ni storil, klikni *Ne* in mu povej. |

## Dnevnik

Dnevnik je v mapi `C:\ProgramData\Sokol\log`. Zadnjih 30 vrstic pokaže:

```powershell
Get-Content C:\ProgramData\Sokol\log\sokol.log -Tail 30 -Encoding UTF8
```

Ključa v dnevniku ni. Zagoni, ustavitve in resne težave so tudi v *Event Viewer* pod *Windows Logs*, *Application*, z imenom `Sokol`.
