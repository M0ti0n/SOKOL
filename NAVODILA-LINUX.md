# SOKOL na strežniku Linux

Na Linuxu teče samo **strežniški del**: pozna imena datotek in odgovarja na iskanja. Okno za iskanje (`sokol-iskanje.exe`) je še vedno za računalnik z Windows 10 ali 11. Kako se uporablja, piše v [NAVODILA.md](NAVODILA.md#okno-na-računalnikih).

## Kaj potrebuješ

- Računalnik s 64-bitnim Linuxom (procesor Intel ali AMD). Preizkušeno na **Ubuntu 24.04 in 26.04**. Drugi Linuxi s sistemom systemd (na primer Debian) najbrž tudi delajo, a niso preizkušeni. Raspberry Pi ne gre.
- Uporabnika, ki sme uporabiti ukaz `sudo`.
- Datoteke morajo biti na diskih **tega** računalnika. Mapa, ki je sama priključena z drugega računalnika, ne gre.
- Da okno datoteko tudi **odpre**, mora biti mapa v omrežju v skupni rabi (Samba). Za samo iskanje to ni potrebno. Kako jo narediš, piše [spodaj](#mapa-v-skupni-rabi-samba).

**Imena v izbranih mapah vidi vsak v krajevnem omrežju.** Zato ne izberi map, ki jih ne smejo videti vsi.

Ukaze vpisuješ v terminal na strežniku ali prek `ssh`.

## Namestitev

### 1. Preveri procesor

```bash
uname -m
```

Pisati mora `x86_64`.

### 2. Prenesi program

Na strani [Releases](https://github.com/M0ti0n/SOKOL/releases) odpri najnovejšo različico. Pod *Assets* desno klikni `sokol-linux-x64.tar.gz` in izberi *Kopiraj naslov povezave*. Nato vpiši `wget`, presledek in prilepi naslov. Za različico 0.3.0 je to:

```bash
wget https://github.com/M0ti0n/SOKOL/releases/download/v0.3.0/sokol-linux-x64.tar.gz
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

Vpraša te po vrsti. Če je v oglatih oklepajih predlog, ga sprejmeš z Enter:

| Vprašanje | Kaj vpišeš |
|---|---|
| Vklopim iskanje? | Enter za da |
| Vrata | Enter za `8098` |
| Naslov SOVE | Enter, če je ne uporabljaš |
| Mapa | na primer `/srv/Narocila`. Velike in male črke so pomembne. |
| Pot do te mape na drugih računalnikih | kako mapo odpreš v Windows, na primer `\\192.168.1.20\Narocila`. Predlog iz Sambe ima ime strežnika; če ga Windows ne najde, namesto imena vpiši številko. Če mapa ni v skupni rabi, pritisni Enter. |
| Še ena mapa | Enter, če je to vse |
| Ura nočnega pregleda | Enter za `02:00` |

Če storitev mape ne sme brati, pokaže ukaz in vpraša, ali ga izvede. Vpiši `d` in Enter. Pri mapi v `/home/…` je to običajno.

Na koncu piše **Nameščeno**. SOKOL se od zdaj zažene sam ob vsakem zagonu računalnika.

### 7. Poglej stanje

```bash
sudo sokol status
```

Dobro je, če piše **Iskanje dela. Naslov za okno SOKOL:** in številka, na primer `192.168.1.20`. Zapiši si jo.

### 8. Okno na računalniku z Windows

Z iste strani različice prenesi `sokol-iskanje.exe`, ga zaženi in vpiši naslov, ki si ga zapisal. Vpiši `prirobnica`: datoteka se mora pokazati.

## Mapa v skupni rabi (Samba)

To potrebuješ samo, da okno datoteke odpira. Če mapo v Raziskovalcu že odpreš, ta del preskoči.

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

Ne izpiše ničesar. Zdaj v Windows v Raziskovalcu vpiši `\\192.168.1.20\Narocila` (s svojo številko) in se prijavi z imenom in geslom od prej. Ko se mapa odpre, na strežniku še enkrat zaženi setup in pri vprašanju o poti vpiši isto pot:

```bash
sudo sokol setup
```

## Kaj preizkusi

- [ ] `status` je brez besede **NAPAKA**
- [ ] okno najde datoteko, dvojni klik jo odpre
- [ ] dodaj, preimenuj in izbriši datoteko: okno to pokaže v nekaj sekundah
- [ ] **znova zaženi strežnik** (`sudo reboot`) in z računalnika poglej, ali iskanje spet dela
- [ ] naslednje jutro: `status` pokaže nočni pregled

Ponovnega zagona celega računalnika ni bilo mogoče preizkusiti vnaprej, zato je ta točka pomembna.

## Posodobitev in spremembe nastavitev

Prenesi novo datoteko in jo razpakiraj kot v korakih 2 do 4. Nato:

```bash
sudo ./sokol setup
```

Pri vsakem vprašanju pritisni Enter: stare nastavitve ostanejo. Če hočeš samo spremeniti nastavitve, je dovolj `sudo sokol setup`. Mapo s seznama odstraniš tako, da namesto nje vpišeš `-`.

## Odstranitev

```bash
sudo sokol uninstall
```

Vpraša, ali res, in ali izbriše tudi nastavitve in dnevnik. Vzame nazaj tudi pravice, ki jih je dal. Tvojih datotek se ne dotakne.

## Kaj je drugače kot na Windows

| | |
|---|---|
| Kdo sme iskati | SOKOL odgovarja samo naslovom krajevnega omrežja. Če je vklopljen požarni zid `ufw`, setup vanj doda pravilo in ga ob odstranitvi izbriše. Zidu `firewalld` ne spreminja, pokaže pa ukaza. |
| Ključ za SOVO | Ni šifriran. Je v datoteki, ki jo smeta brati samo skrbnik (`root`) in SOKOL. |
| Imena | `Nosilec.dwg` in `nosilec.dwg` sta na Linuxu dve datoteki in SOKOL pokaže obe. |
| Kje je kaj | program v `/opt/sokol`, nastavitve v `/etc/sokol`, dnevnik v `/var/log/sokol` |

## Kaj pomenijo sporočila

| Sporočilo | Kaj narediš |
|---|---|
| Ta ukaz potrebuje skrbniške pravice | Pred ukaz napiši `sudo`. |
| Ta Linux ne uporablja sistema systemd | Na tem Linuxu SOKOL ne gre. To se zgodi tudi v vsebniku (Docker). |
| `sokol: command not found` | Program še ni nameščen. Pojdi v mapo s prenosom in napiši `./sokol`. |
| Natančnejšo pravico omogoči paket »acl« | Zaženi `sudo apt install acl`, nato še enkrat setup. |
| Linux ne dovoli spremljati toliko map | Zaženi `sudo sokol setup`, ki mejo dvigne. Do takrat se spremembe pokažejo v 10 minutah. |
| map brez pravice branja: 3 | Toliko podmap SOKOL ne sme brati, zato njihovih datotek ni na seznamu. |
| Okno: SOKOL ne odgovarja | Preveri številko strežnika in ali sta računalnika v istem omrežju. Na strežniku poglej `sudo sokol status`. |
| SOKOL NE TEČE | Počakaj pol minute. Če še vedno ne teče, zaženi spodnji ukaz. |

```bash
sudo systemctl start sokol
```

Ne izpiše ničesar. Zadnjih 30 vrstic dnevnika pokaže:

```bash
sudo tail -n 30 /var/log/sokol/sokol.log
```

Druga sporočila so opisana v [NAVODILA.md](NAVODILA.md#kaj-pomenijo-sporočila).
