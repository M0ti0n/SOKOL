# SOKOL: navodila

## Kaj dela

SOKOL teče na strežniku Windows, na katerem so risbe. Pozna **imena** vseh risb v izbranih mapah in jih sproti sporoča SOVI, da jih lahko v SOVI hitro najdeš. Novo, preimenovano ali izbrisano
risbo SOVA pozna v nekaj sekundah.

- Risb nikoli ne odpre, ne kopira in ne spremeni.
- Zažene se sam ob vsakem zagonu strežnika, tudi če se nihče ne prijavi.
- Nima okna in ne strani v brskalniku. Iščeš v SOVI.

Na seznamu so:

| Datoteke | Kje |
|---|---|
| DWG, DXF, STEP, STP | povsod v izbranih mapah |
| PDF, PNG, JPG, TIF | **samo v mapi `RISBE`** in v mapah pod njo, da ponudb in pogodb ni v iskanju |

Skrite datoteke in imena, ki se začnejo z `~` ali piko, niso na seznamu.

## Preden začneš

- Potrebuješ 64-bitni **Windows Server 2016 ali novejši** (2016, 2019, 2022, 2025; tudi brez namizja). Različico pokaže ukaz `winver` v meniju Start.
- SOKOL mora teči **na strežniku, na katerem so risbe**, ne na strežniku SOVE.
- Pripravi naslov SOVE, na primer `http://192.168.1.10:8095`, in ključ, ki se začne s `sova_`. Naredi ga skrbnik v SOVI. SOVA mora za to že imeti svoj del za SOKOLA.
  Prvi preizkus (korak 3) dela tudi brez SOVE.

Vse ukaze vpisuješ v **PowerShell kot skrbnik**: v meniju Start vpiši `PowerShell`, desno klikni *Windows PowerShell* in izberi *Zaženi kot skrbnik* (*Run as administrator*).

## Namestitev

### 1. Prenesi program

Na strani repozitorija na GitHubu klikni *Actions*, izberi zadnji zeleni zagon in spodaj pod *Artifacts* prenesi `sokol`. Za to moraš biti prijavljen v GitHub. Ko bo izdana prva različica, bo program
tudi pod *Releases*, brez prijave.

Preneseš datoteko `sokol.zip`. Pojdi v mapo s prenosi:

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

Izpiše 64 črk in številk. Zdaj pokaži še pravega:

```powershell
Get-Content .\sokol.exe.sha256
```

Začetek vrstice mora biti **enak** kot prej. Isti odtis piše tudi na strani zagona na GitHubu (*Summary*). Če ni enak, datoteke ne zaženi in jo prenesi znova.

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

Čez nekaj časa se pokaže, koliko risb katere vrste je in koliko časa je trajalo:

```
Pregledujem D:\Narocila ... (Ctrl+C prekine)
  risb: 48.211, map: 9.120, čas: 6.4 s
  .dwg         31.022
  .pdf         12.480
  ...
Nič ni bilo poslano in nič spremenjeno.
```

Preveri, ali so številke smiselne. Če je PDF-jev 0, se mapa z risbami morda ne imenuje `RISBE`; ime lahko vpišeš pri namestitvi.

### 4. Namesti

```powershell
.\sokol.exe setup
```

Vpraša te po vrsti (če je v oglatih oklepajih predlog, ga sprejmeš z Enter):

| Vprašanje | Kaj vpišeš |
|---|---|
| Naslov SOVE | na primer `http://192.168.1.10:8095` |
| Ključ iz SOVE | ključ `sova_…`. Med pisanjem se ne vidi nič, tudi zvezdic ni. Prilepiš ga z desnim klikom. |
| Mapa | pot na tem strežniku, na primer `D:\Narocila` |
| Kratko ime te mape za SOVO | na primer `narocila`. Isto ime potrebuje skrbnik v SOVI. |
| Še ena mapa | Enter, če je to vse |
| Slike in PDF štejejo samo v mapah s tem imenom | Enter za `RISBE` |
| Ura nočnega pregleda | Enter za `02:00` |

Potem SOKOL preveri SOVO, se namesti in zažene.

**Če storitev mape ne sme brati**, pokaže ukaz in vpraša, ali ga izvede. Vpiši `d` in Enter. Ukaz storitvi dovoli samo gledati imena map in datotek, vsebine ne more brati. Pri zelo veliki mapi lahko
traja več minut; okna ne zapiraj.

Na koncu piše **Nameščeno** in pod tem je stanje.

### 5. Poglej stanje

```powershell
& "C:\Program Files\Sokol\sokol.exe" status
```

Pokaže se na primer:

```
SOKOL 0.1.0 teče od 26. 12. 2026 ob 9:12:21 (pred 5 min)

D:\Narocila  (v SOVI: narocila)
  risb:                     48.211
  zadnji stik s SOVO:       26. 12. 2026 ob 9:17:02 (pravkar)
  ves seznam v SOVI:        26. 12. 2026 ob 9:12:34 (pred 5 min)
  zadnja sprememba:         26. 12. 2026 ob 9:16:40 (pravkar)
  zadnji nočni pregled:     od zagona SOKOLA še ne
  map brez pravice branja:  0
  zadnja težava:            ni je bilo
```

Dobro je, če je zadnji stik s SOVO star manj kot dve minuti in ni vrstice z besedo **NAPAKA**.

## Kontrolni seznam za pravi strežnik

- [ ] najprej `check`: število risb je smiselno in strežnik medtem ni počasen
- [ ] `setup`, nato `status`: brez napak
- [ ] shrani risbo: v SOVI jo najdeš v nekaj sekundah (ko ima SOVA svoj del)
- [ ] preimenuj mapo **preizkusnega** naročila: v SOVI so njene risbe na novem mestu
- [ ] **znova zaženi strežnik, ne prijavi se in v SOVI poglej, ali se je SOKOL spet oglasil**
- [ ] izklopi in vklopi strežnik SOVE: SOKOL se poveže sam (lahko traja do 5 minut)
- [ ] naslednje jutro: `status` pokaže nočni pregled

Ponovnega zagona celega strežnika ni bilo mogoče preizkusiti vnaprej, zato je ta točka pomembna.

## Posodobitev

Prenesi novo datoteko in jo preveri kot v korakih 1 in 2. Če mapa `sokol` od prejšnjič še obstaja, jo prej izbriši. Nato:

```powershell
.\sokol.exe setup
```

Pri vsakem vprašanju pritisni Enter: stare nastavitve in ključ ostanejo. SOKOL ustavi storitev, zamenja program in jo spet zažene. Enako spremeniš nastavitve: pri tistem vprašanju vpišeš novo vrednost.
Mapo s seznama odstraniš tako, da namesto nje vpišeš `-`.

## Odstranitev

Najbolje iz mape s preneseno datoteko:

```powershell
.\sokol.exe uninstall
```

Vpraša, ali res, in ali izbriše tudi nastavitve, ključ in dnevnik. Vzame nazaj tudi pravico za branje, če jo je dal. Risb se ne dotakne. Če prenesene datoteke nimaš več:

```powershell
& "C:\Program Files\Sokol\sokol.exe" uninstall
```

Tako ostane ena začasna datoteka v `C:\Windows\Temp`, ki jo Windows izbriše ob naslednjem zagonu strežnika.

V SOVI potem prekliči ključ.

## Kaj pomenijo sporočila

| Sporočilo | Kaj narediš |
|---|---|
| Ta ukaz potrebuje skrbniške pravice | PowerShell zaženi kot skrbnik. |
| SOVA ne odgovarja na … | Preveri, ali strežnik SOVE deluje in ali je naslov pravi. SOKOL poskuša sam naprej in pošlje vse, kar se je medtem spremenilo. |
| SOVA ne sprejme ključa | Ključ je napačen ali preklican. V SOVI naredi novega in zaženi `setup`. |
| SOVA na … še ne pozna SOKOLA | SOVA še nima svojega dela. Posodobi SOVO; SOKOLU ni treba storiti ničesar. |
| Na … odgovarja nekaj, kar ni SOVA | Naslov ali vrata (številka za dvopičjem) niso prava. Zaženi `setup`. |
| Potrdilo (certifikat) SOVE ni zaupanja vredno | Velja za `https`. Strežnik Windows mora zaupati potrdilu SOVE. SOKOL ga namenoma ne preskoči. |
| Mape … ni | Preveri, ali je disk priključen in ali se mapa še tako imenuje. Stari seznam v SOVI ostane. |
| Mapa … je prazna. To ne šteje kot izbrisane risbe | Najbrž je priključen napačen disk. Stari seznam v SOVI ostane, dokler v mapi spet kaj ni. |
| SOKOL ne sme brati mape … | Zaženi `setup`, ki ponudi pravico. |
| map brez pravice branja: 3 | Toliko podmap storitev ne sme brati, zato njihovih risb ni na seznamu. Če jih potrebuješ, daj storitvi `NT SERVICE\Sokol` pravico za branje teh map. |
| SOVA je zavrnila sporočilo | Napaka v programu. Pošlji dnevnik tistemu, ki SOKOLA vzdržuje. |
| Windows računu storitve ne dovoli prijave | Pravilnik v domeni prepoveduje prijavo storitev. Povej skrbniku domene; sporočilo pove, katero nastavitev potrebuje. |
| SOKOL NE TEČE | Počakaj eno minuto. Če še vedno ne teče, ga zaženi s spodnjim ukazom. |

```powershell
Start-Service Sokol
```

Ne izpiše ničesar. Potem spet poglej `status`.

## Dnevnik

Dnevnik je v mapi `C:\ProgramData\Sokol\log`. Zadnjih 30 vrstic pokaže:

```powershell
Get-Content C:\ProgramData\Sokol\log\sokol.log -Tail 30 -Encoding UTF8
```

Ključa v dnevniku ni. Zagoni, ustavitve in resne težave so tudi v *Event Viewer* pod *Windows Logs*, *Application*, z imenom `Sokol`.
