namespace Luma;

public static partial class StabilityPage
{
    private static string Advice(Group group, bool ro)
    {
        string L(string en, string romanian) => ro ? romanian : en;
        return group switch
        {
            Group.Shutdown => L(
                "Windows detected an incomplete shutdown on the next boot. A freeze, a stop error or a loss of power can all lead to this. Check nearby events before drawing conclusions about the power supply.",
                "La următoarea pornire, Windows a detectat o oprire incompletă. Cauza poate fi o blocare, o eroare de oprire sau întreruperea alimentării. Verifică evenimentele din același interval înainte de a trage concluzii despre sursă."),
            Group.Stop => L(
                "Windows reported a restart after a stop error. Find the stop code in Event Viewer and compare it with recent driver or hardware changes. Keep any memory dumps private.",
                "Windows a raportat o repornire după o eroare de oprire. Caută codul erorii în Vizualizator evenimente și compară-l cu modificările recente ale driverelor sau componentelor. Păstrează private fișierele de memorie."),
            Group.Hardware => L(
                "WHEA can report errors that hardware corrected. Read the hardware record in Event Viewer. If the same component appears repeatedly, check the manufacturer's diagnostics.",
                "WHEA poate semnala și erori corectate de componente. Citește înregistrarea în Vizualizator evenimente. Dacă apare repetat aceeași componentă, consultă instrumentele de diagnosticare ale producătorului."),
            Group.FileSystem => L(
                "NTFS flagged a volume. Protect important files first, identify the affected volume in Event Viewer and review its status with the drive manufacturer before attempting repairs.",
                "NTFS a semnalat o problemă pe un volum. Protejează întâi fișierele importante, identifică volumul în Vizualizator evenimente și verifică starea acestuia cu producătorul înainte de a încerca reparații."),
            Group.Transfer => L(
                "Disk events can indicate unreadable blocks (7), I/O errors (51) or retries (153). Protect important data and check which device is involved. One retry alone cannot establish that the drive is failing.",
                "Aceste evenimente pot semnala blocuri ilizibile (7), erori de acces (51) sau reîncercări (153). Protejează datele importante și verifică dispozitivul afectat. O singură reîncercare nu dovedește defectarea discului."),
            Group.Detached => L(
                "Windows lost access to a disk unexpectedly. Check whether external storage was unplugged. Repeated disconnects merit checking the connection and backing up accessible data.",
                "Windows a pierdut brusc accesul la un disc. Verifică dacă ai deconectat o unitate externă. Dacă se repetă, verifică legătura și păstrează o copie de siguranță a datelor accesibile."),
            Group.Reset => L(
                "A storage request timed out and Windows requested a reset. If it repeats, review the controller and disk diagnostics and consult the hardware vendor. Avoid changing timeout values.",
                "O solicitare de stocare a depășit timpul permis, iar Windows a cerut o resetare. Dacă se repetă, verifică diagnosticul controlerului și discului cu producătorul. Evită schimbarea timpilor de așteptare."),
            Group.Service => L(
                "A service ended unexpectedly. Identify it in Event Viewer and check the related app or driver. A single event can occur during an app update.",
                "Un serviciu s-a închis neașteptat. Identifică-l în Vizualizator evenimente și verifică aplicația sau driverul asociat. Poate fi un incident izolat în timpul unei actualizări."),
            Group.Updates => L(
                "Windows Update recorded an installation failure. Check Update history for the affected update, the error code and any successful retry.",
                "Windows Update a raportat o instalare nereușită. În istoricul actualizărilor, verifică actualizarea afectată, codul de eroare și eventualele reîncercări reușite."),
            Group.Crash => L(
                "An application exited unexpectedly. Use Reliability Monitor to identify the app, then check its updates and add-ins. A named faulting module can be a symptom.",
                "O aplicație s-a închis neașteptat. Identific-o în istoricul de fiabilitate și verifică actualizările și extensiile. Modulul indicat în raport poate fi doar locul unde eroarea s-a manifestat."),
            Group.Hang => L(
                "An app stopped responding. Compare its timing with other resource or storage events. Repeated hangs in one app warrant a check for updates.",
                "O aplicație nu a mai răspuns. Compară momentul cu alte evenimente de stocare sau de utilizare a resurselor. Dacă se repetă în aceeași aplicație, caută actualizări."),
            Group.Runtime => L(
                "The .NET runtime recorded an application error, possibly alongside an application crash. Check the app's entry in Reliability Monitor before considering changes to Windows.",
                "Mediul .NET a semnalat o eroare, posibil asociată închiderii neașteptate a unei aplicații. Verifică aplicația în istoricul de fiabilitate înainte de a lua în calcul schimbări în Windows."),
            _ => throw new System.ArgumentOutOfRangeException(nameof(group))
        };
    }
}
