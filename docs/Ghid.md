# Luma 1.1 pentru Windows 11 x64

**Începe cu Demo.cmd.** Aplicația va afișa date fictive, va păstra modificările în memorie și va bloca intervențiile asupra sistemului. Poți încerca previzualizarea, simularea și restaurarea preferințelor. Datele demo dispar la închidere.

Pentru modul normal, deschide **Luma.exe** ca utilizator standard. Nu trebuie instalat un runtime separat. Aplicația nu are semnătură digitală. Verifică proveniența înainte de folosire. Nu dezactiva protecțiile Windows. Prima pornire poate dura cât se extrag componentele .NET în directorul temporar al contului.

## Verifică mai întâi

1. În **Settings → Language** selectează **Română**. Setarea se aplică imediat. Descrierile serviciilor furnizate de sistem rămân în limba originală.
2. Folosește **Ctrl K** și scrie „extensii”. Deschide detaliile setării pentru a vedea calea din registru și sursa. **Esc** închide căutarea.
3. În **Personalizare** selectează **Activ** pentru afișarea extensiilor. Deschide **Verifică**. În modul normal, modificarea se face doar după **Aplică modificările** și confirmare. **Implicit** înseamnă că valoarea lipsește. Un comportament implicit poate fi deja activ.
4. **Copii de siguranță** păstrează setările dinaintea fiecărei modificări. Găsești data, ora, câte setări s-au schimbat și care sunt. **Restaurează** readuce toate setările din acel moment, iar din detalii poți reveni doar la cele schimbate atunci.
5. **Istoric → Verifică restaurarea** pregătește revenirea la valorile inițiale. Verifică din nou planul. Dacă între timp s-au făcut alte modificări, Luma exclude valorile în conflict pentru a nu le suprascrie. O cheie nouă poate rămâne goală după ștergerea valorii.
6. Respectă indicațiile de actualizare pentru fiecare setare. Unele necesită deconectare sau repornire. Luma nu închide automat aplicațiile tale.

Profilurile propun doar preferințe ale contului curent. Importul JSON înlocuiește planul după confirmare. Exportul include valorile explicite și alegerile în așteptare, fără valorile implicite sau personalizate. Profilurile nu constituie copii complete ale calculatorului.

## Copii și puncte de restaurare

- Copia setărilor se face automat înainte de fiecare aplicare sau restaurare. Dacă nu poate fi salvată, Luma nu schimbă nimic. Poți crea și una manuală. Luma nu șterge singură copiile.
- Pentru cel puțin 5 setări deodată, pentru setări sensibile, pentru servicii și pentru setările de stabilitate, Luma propune și un punct de restaurare Windows. Se cer drepturi de administrator. În **Copii de siguranță** alegi dacă îl vrei la modificări mari, la orice modificare sau niciodată.
- Windows creează cel mult un punct de restaurare la 24 de ore. Luma îți spune când l-a păstrat pe cel anterior. Dacă Protecția sistemului este oprită, o poți activa din **Setări de stabilitate**. Luma nu o activează fără acordul tău.
- Copia setărilor nu include fișiere, aplicații eliminate sau reparații.

## Ce oferă aplicația

- **Favorite** grupează preferințele marcate cu steluță. Căutarea acceptă și text fără diacritice. În Setări poți selecta pagina inițială, memorarea poziției în sesiunea curentă, afișarea detaliilor tehnice și ascunderea setărilor indisponibile.
- **Profiluri** compară selecția cu valorile PC-ului. Salvează un profil local din valorile explicite sau doar din planul propus. La import, valorile necunoscute sunt separate de cele disponibile. Nu se execută comenzi din profiluri. Poți salva un plan înainte să închizi aplicația. Un plan nesalvat se pierde la ieșire.
- **Istoric** afișează copiile registrului și evenimentele locale. În caz de conflict, poți previzualiza restaurarea valorilor care încă se potrivesc. Verifică întotdeauna lista finală. O eroare după prima scriere declanșează o încercare de revenire. Dacă altă aplicație schimbă o valoare între timp, Luma evită suprascrierea acesteia.
- **Raport de stabilitate** verifică, la cerere, evenimentele de sistem și aplicații din ultimele 24 de ore, 7 zile sau 30 de zile, stocarea și câteva indicii de repornire. Mai multe evenimente pot aparține aceleiași probleme. Un jurnal gol nu garantează că PC-ul este sănătos. Poți previzualiza un raport fără datele personale din mesaje înainte să îl salvezi.

## Operațiuni separate

Acțiunile din secțiunile următoare folosesc confirmări și fluxuri proprii, în afara planului de preferințe **Verifică**.

- **Aplicații** prezintă programele înregistrate și permite selectarea unor aplicații Store pentru eliminare din contul tău. Verifică lista completă, inclusiv selecțiile ascunse prin filtrare. Dezinstalarea poate șterge date locale. Reinstalarea din Store depinde de disponibilitatea aplicației. Dacă un lot se oprește, aplicațiile deja eliminate rămân dezinstalate.
- **OneDrive** verifică profilul curent. Citește întâi **OneDrive.md**. Descarcă fișierele necesare, verifică o copie independentă, oprește backupul folderelor, deconectează conturile și închide clientul. Pentru instalări comune, toți utilizatorii trebuie să își verifice datele. Luma poate porni dezinstalatorul oficial și poate curăța separat intrarea de pornire recunoscută. Poți ascunde reversibil o pictogramă personală reziduală recunoscută, dacă sunt îndeplinite condițiile. Raportul înainte și după operațiune se poate salva separat. Aplicația nu șterge folderele utilizatorilor. Nu garantează eliminarea tuturor urmelor sau prevenirea reinstalării.
- **Stocare** arată spațiul liber, Coșul de reciclare și fișierele temporare și deschide instrumentele Windows de curățare. Luma nu șterge fișiere.
- **Actualizări aplicații** verifică prin WinGet doar la cerere și necesită internet. WinGet poate actualiza datele locale ale sursei. Închide și salvează ce ai deschis în aplicațiile vizate. Cele 14 identificatoare acceptate pentru actualizări x64 trebuie să treacă verificări suplimentare. Celelalte rezultate pot fi consultate. Actualizarea poate cere drepturi de administrator și nu se poate anula din istoricul Luma.
- **Servicii** prezintă starea curentă, tipul de pornire și dependențele. Pentru o listă limitată de servicii opționale, numai dacă sunt oprite și fără servicii dependente confirmate, poți schimba tipul de pornire. Atenție, această schimbare afectează toți utilizatorii. Revenirea se face în același card, după o verificare. Luma nu oprește servicii și nu repornește PC-ul.
- **Pornire** permite căutarea după sursă și deschide interfața Windows pentru activare sau dezactivare. Modificările din alte aplicații nu sunt salvate de Luma.
- **Performanță** listează planurile de alimentare deja prezente în Windows. Activarea este separată de profiluri și imediată după confirmare. Poți reveni pe aceeași pagină dacă planul anterior mai există și cel activ nu s-a schimbat între timp.
- **Starea sistemului** oferă diagnosticare și reparații Windows la cerere. Operațiunile de reparare pot modifica fișiere de sistem. Sunt necesare drepturi de administrator pentru utilitarele respective. Consultă rezultatul în Windows. Codul de ieșire singur nu confirmă că sistemul este sănătos.

## Setări de stabilitate

Fiecare setare arată valoarea de acum, sursa și butonul de restaurare. **Aplică recomandările** le schimbă pe cele recomandate cu o singură cerere de administrator. Setările opționale sunt doar pentru probleme concrete.

- **Protecția sistemului** permite punctele de restaurare. Oprirea se face din Windows, deoarece șterge punctele existente.
- **Copie periodică a registrului** repornește copia integrată din folderul RegBack.
- **Pornire rapidă** oprită înseamnă o pornire curată de fiecare dată, puțin mai lentă.
- **Fișier de paginare** automat previne închiderea aplicațiilor când se termină memoria.
- **Fișier cu raportul erorii** și **Repornire după ecranul albastru** ajută la găsirea cauzei.
- **Driverele din Windows Update** și **Economisire PCI Express** sunt opționale. Citește avertizarea înainte.
- **Verificare rapidă** arată dispozitivele fără driver funcțional, dacă Driver Verifier a rămas pornit și dacă mediul de recuperare este disponibil.

Luma nu include trucuri precum schimbarea TdrDelay, oprirea fișierului de paginare sau dezactivarea protecțiilor. Microsoft cere ca valorile TDR să nu fie modificate de utilizatori.

## Dispozitive

- **Mouse**: mișcare fără accelerație, viteza 1:1 și un test pentru rata de raportare și butoane uzate.
- **Tastatură**: repetare mai rapidă, fără mesajele de la Shift și Num Lock, fără schimbarea accidentală a limbii și un test pentru taste apăsate împreună sau uzate. Tastele sunt numărate, nu salvate.
- **Căști și boxe**: test stânga și dreapta, îmbunătățirile driverului, controlul exclusiv, volumul în timpul apelurilor și repornirea serviciului audio.
- **Microfon**: un test de cinci secunde spune dacă vocea este prea înceată, distorsionată sau acoperită de zgomot. Sunetul este măsurat în memorie și nu se salvează. Luma te anunță și când accesul la microfon este oprit sau când folosești microfonul unor căști Bluetooth, care reduce calitatea muzicii.
- **Conexiune**: economisirea USB la priză. Dezactiveaz-o dacă un dispozitiv se deconectează sau răspunde greu după o pauză.

Opțiunile **Activ** și **Inactiv** trec prin pagina **Verifică**. Celelalte se aplică după confirmare și se restaurează din același card. Lista lor este și în **Copii de siguranță**.

## Limitele versiunii

Setările din registru și planurile de alimentare au fost aplicate și anulate într-o mașină virtuală cu Windows 11 build 26100. La fel și copiile, punctele de restaurare și schimbarea unui serviciu. DISM, SFC și CHKDSK au rulat până la capăt în aceeași mașină. Setările de stabilitate și cele pentru dispozitive au fost aplicate și restaurate tot acolo, cu mouse, tastatură și placă audio simulate. Căștile reale, Bluetooth și dispozitivele wireless nu au putut fi testate. Dezinstalările și actualizările WinGet nu au fost încă testate real. Înaintea utilizării reale, păstrează copii de siguranță independente. Luma nu promite o creștere a performanței. O scriere verificată poate fi ignorată de Windows din cauza politicilor sau a versiunii.

Preferințele și istoricul se află în `%LocalAppData%\Luma11`. Păstrează acest director pentru restaurări. Verifică **NOTICE.txt** pentru atribuirile terților.
