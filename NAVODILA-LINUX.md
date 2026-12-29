# SOKOL na strežniku Linux

Na Linux namestiš **strežniški del**: pozna imena datotek in ima stran za brskalnik. Iščeš in nastavljaš v brskalniku na kateremkoli računalniku ali tablici. Datoteke z dvojnim klikom odpira samo program za Windows, [opisan tukaj](NAVODILA.md#okno-na-računalnikih).

## Kaj potrebuješ

- Računalnik s 64-bitnim Linuxom (procesor Intel ali AMD). Preizkušeno na **Ubuntu 24.04 in 26.04**. Drugi Linuxi s sistemom systemd (na primer Debian) najbrž tudi delajo, a niso preizkušeni. Raspberry Pi ne gre.
- Uporabnika, ki sme uporabiti ukaz `sudo`.
- Datoteke morajo biti na diskih **tega** računalnika. Mapa, ki je sama priključena z drugega računalnika, ne gre.
- Da program za Windows datoteko tudi **odpre**, mora biti mapa v omrežju v skupni rabi (Samba). Za samo iskanje to ni potrebno. Kako jo narediš, piše [spodaj](#mapa-v-skupni-rabi-samba).

**Imena v izbranih mapah vidi vsak v krajevnem omrežju.** Zato ne izberi map, ki jih ne smejo videti vsi.

Ukaze vpisuješ v terminal na strežniku ali prek `ssh`.

## Namestitev

### 1. Preveri procesor

```bash
uname -m
```

Pisati mora `x86_64`.

### 2. Prenesi program

Na strani [Releases](https://github.com/M0ti0n/SOKOL/releases) odpri najnovejšo različico. Pod *Assets* desno klikni `sokol-linux-x64.tar.gz` in izberi *Kopiraj naslov povezave*. Nato vpiši `wget`, presledek in prilepi naslov. Za različico 0.4.0 je to:

```bash
wget https://github.com/M0ti0n/SOKOL/releases/download/v0.4.0/sokol-linux-x64.tar.gz
```

Na koncu piše `saved` ali `shranjeno`.

### 3. Preveri, da je datoteka prava

```bash
sha256sum sokol-linux-x64.tar.gz
```

Izpiše 64 črk in številk. **Enake** morajo biti kot na strani različice na GitHubu. Če niso, datoteko prenesi znova.

### 4. Razpakiraj

```bash
tar -xzf sokol-linux-x64.tar.gz
```

Ne izpiše ničesar. V mapi je zdaj program `sokol`.

### 5. Najprej samo preštej

Ta ukaz nič ne namesti in nič ne pošlje. Namesto `/srv/Narocila` vpiši svojo mapo:

```bash
sudo ./sokol check /srv/Narocila
```

Pokaže, koliko datotek in risb je. Na koncu piše *Nič ni bilo poslano in nič spremenjeno.*

Če za preizkus še nimaš mape, jo naredi in vanjo daj nekaj datotek:

```bash
sudo mkdir -p /srv/Narocila/2026/N26-0001/RISBE
```

Ne izpiše ničesar. Še prazna datoteka za preizkus:

```bash
sudo touch /srv/Narocila/2026/N26-0001/RISBE/prirobnica.dwg
```

Tudi ta ne izpiše ničesar.

### 6. Namesti

```bash
sudo ./sokol setup
```

Ne vpraša ničesar. Na koncu se pokaže:

```
Nameščeno. SOKOL se odslej zažene sam ob vsakem zagonu strežnika.
Zdaj odpri to stran v brskalniku na kateremkoli računalniku v omrežju in izberi mape:

  Naslov:  http://192.168.1.20:8098/#nastavitve
  Koda:    K7PMQ-3XR9T
```

### 7. Izberi geslo in mape

To narediš v brskalniku na svojem računalniku:

1. Odpri **naslov**, ki ga je pokazal ukaz.
2. Vpiši **kodo** in izberi geslo za nastavitve. Za iskanje gesla ni.
3. Klikni **Dodaj mapo**, poišči mapo s klikanjem in klikni **Izberi to mapo**.
4. Če je mapa v skupni rabi, preveri še **pot na drugih računalnikih**, na primer `\\192.168.1.20\Narocila`. Sicer pusti prazno.
5. Klikni **Shrani spremembe**. Ob mapi se pokaže **V redu** in število datotek.

**Če piše, da SOKOL mape ne sme videti**, stran pokaže tudi ukaz. Pri mapah v `/home/…` je to običajno. Klikni *Kopiraj*, ga prilepi v terminal na strežniku in pritisni Enter. Ukaz pove, kaj bo naredil; Enter pomeni da. Nato na strani klikni *Poskusi znova*.

### 8. Poišči

Klikni *Na iskanje* in vpiši `prirobnica`: datoteka se mora pokazati. Iskanje odpreš na vsakem računalniku z naslovom `http://192.168.1.20:8098` (s svojo številko). Kaj vse znaš vpisati, piše v [NAVODILA.md](NAVODILA.md#iskanje).

### 9. Program za Windows, če hočeš datoteke odpirati

Z iste strani različice prenesi `sokol-iskanje.exe`, ga zaženi in vpiši isti naslov.

### Varna povezava (https)

Brskalnik pri navadnem naslovu piše *Ni varno*, ker povezava ni šifrirana. Tako kot pri KOS, SOVI in DETELU to uredi en ukaz na strežniku:

```bash
sudo sokol https
```

Če na strežniku še ni programa Caddy, ga ukaz namesti; za to potrebuje internet in nekaj minut. Na koncu piše **https dela** in naslov, na primer `https://192.168.1.20:8446`. Navaden naslov dela naprej; SOVA, DETEL in okno ga lahko uporabljajo kot prej.

Uporablja **isti certifikat** kot KOS, GNEZDO, SOVA in DETEL na istem strežniku. Računalniki, ki jim že zaupajo, ne potrebujejo ničesar. Če pozneje na strežniku znova zaženeš `https.sh` od GNEZDA, potem še enkrat zaženi `sudo sokol https`.

Računalnik z Windows, ki strežniku še ne zaupa, potrebuje enkrat ukaz, ki ga pokažeta `https` in stran (*Nastavitve*, *Varna povezava*). Zaženeš ga v PowerShellu na tistem računalniku in klikneš **Da**. Potem povsem zapri brskalnik in odpri naslov s `https`.

Če strežnik dobi drugo ime ali številko, zaženi ukaz še enkrat. Izklopiš ga tako, da na koncu dodaš `off`.

### SOVA in DETEL

Naslov, ki ga vpišeš v njunih nastavitvah, je v nastavitvah SOKOLA pri *Drugi programi*. Kako, piše v [NAVODILA.md](NAVODILA.md#sova-detel-in-drugi-programi).

## Mapa v skupni rabi (Samba)

To potrebuješ samo, da program za Windows datoteke odpira. Če mapo v Raziskovalcu že odpreš, ta del preskoči.

Namesti Sambo:

```bash
sudo apt install samba
```

Vpraša, ali nadaljuje. Potrdi z Enter. Nato dodaj mapo v nastavitve; ves ukaz je v eni vrstici:

```bash
printf '\n[Narocila]\n   path = /srv/Narocila\n   read only = yes\n' | sudo tee -a /etc/samba/smb.conf
```

Izpiše iste vrstice. `read only = yes` pomeni, da se datoteke iz Windows ne dajo spremeniti; za preizkus je to najbolj varno.

Določi geslo za Sambo. Namesto `ime` vpiši svoje uporabniško ime na tem Linuxu:

```bash
sudo smbpasswd -a ime
```

Dvakrat vpraša za geslo, med pisanjem se ne vidi nič. Na koncu piše `Added user`.

```bash
sudo systemctl restart smbd
```

Ne izpiše ničesar. Zdaj v Windows v Raziskovalcu vpiši `\\192.168.1.20\Narocila` (s svojo številko) in se prijavi z imenom in geslom od prej. Ko se mapa odpre, isto pot vpiši v nastavitvah na strani, pri *Pot do te mape na drugih računalnikih*.

## Kaj preizkusi

- [ ] v nastavitvah ob mapi piše **V redu**
- [ ] stran v brskalniku najde datoteko; program za Windows jo z dvojnim klikom odpre
- [ ] dodaj, preimenuj in izbriši datoteko: iskanje to pokaže v nekaj sekundah
- [ ] **znova zaženi strežnik** (`sudo reboot`) in z računalnika poglej, ali iskanje spet dela
- [ ] naslednje jutro: v nastavitvah ob mapi piše čas nočnega pregleda

Ponovnega zagona celega računalnika ni bilo mogoče preizkusiti vnaprej, zato je ta točka pomembna.

## Posodobitev in spremembe nastavitev

Prenesi novo datoteko in jo razpakiraj kot v korakih 2 do 4. Nato:

```bash
sudo ./sokol setup
```

Ne vpraša ničesar in nastavitve ostanejo. Z različice 0.3.0 pokaže še kodo, s katero na strani izbereš geslo.

Nastavitve spreminjaš na strani v brskalniku, z zobnikom desno zgoraj. Če si pozabil geslo, ta ukaz pokaže novo kodo:

```bash
sudo sokol password
```

Stanje pokaže tudi ukaz:

```bash
sudo sokol status
```

Dobro je, če piše **Iskanje dela** in ni besede **NAPAKA**.

## Odstranitev

```bash
sudo sokol uninstall
```

Vpraša, ali res, in ali izbriše tudi nastavitve in dnevnik. Vzame nazaj tudi pravice, ki jih je dal `allow`. Tvojih datotek se ne dotakne.

## Kaj je drugače kot na Windows

| | |
|---|---|
| Kdo sme iskati | SOKOL odgovarja samo naslovom krajevnega omrežja. Če je vklopljen požarni zid `ufw`, setup vanj doda pravilo in ga ob odstranitvi izbriše. Zidu `firewalld` ne spreminja, pokaže pa ukaza. |
| Imena | `Nosilec.dwg` in `nosilec.dwg` sta na Linuxu dve datoteki in SOKOL pokaže obe. |
| Kje je kaj | program v `/opt/sokol`, nastavitve v `/var/lib/sokol` in `/etc/sokol`, dnevnik v `/var/log/sokol` |

## Kaj pomenijo sporočila

| Sporočilo | Kaj narediš |
|---|---|
| Ta ukaz potrebuje skrbniške pravice | Pred ukaz napiši `sudo`. |
| Ta Linux ne uporablja sistema systemd | Na tem Linuxu SOKOL ne gre. To se zgodi tudi v vsebniku (Docker). |
| `sokol: command not found` | Program še ni nameščen. Pojdi v mapo s prenosom in napiši `./sokol`. |
| Natančnejšo pravico omogoči paket »acl« | Zaženi `sudo apt install acl`, nato še enkrat isti ukaz. |
| Vrata … že uporablja drug program | Za ukaz napiši drugo številko: `sudo ./sokol setup 8198`. |
| Linux ne dovoli spremljati toliko map | Zaženi `sudo sokol setup`, ki mejo dvigne. Do takrat se spremembe pokažejo v 10 minutah. |
| map brez pravice branja: 3 | Toliko podmap SOKOL ne sme brati, zato njihovih datotek ni na seznamu. Ukaz, ki to uredi, pokažejo nastavitve na strani. |
| Stran se ne odpre ali okno pravi: SOKOL ne odgovarja | Preveri številko strežnika in ali sta računalnika v istem omrežju. Na strežniku poglej `sudo sokol status`. |
| SOKOL NE TEČE | Počakaj pol minute. Če še vedno ne teče, zaženi spodnji ukaz. |

```bash
sudo systemctl start sokol
```

Ne izpiše ničesar. Zadnjih 30 vrstic dnevnika pokaže:

```bash
sudo tail -n 30 /var/log/sokol/sokol.log
```

Druga sporočila so opisana v [NAVODILA.md](NAVODILA.md#kaj-pomenijo-sporočila).
