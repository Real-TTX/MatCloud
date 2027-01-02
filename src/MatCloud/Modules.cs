using MatCloud.Core.Modules;
using MatDo.CloudModule;
using MatNote.CloudModule;
using ThixCalendar.CloudModule;
using ThixClip.CloudModule;
using ThixContacts.CloudModule;

namespace MatCloud;

/// <summary>
/// The app modules of this build: one line per module. MatCloud's own modules are projects under src/Apps (no new one is written there); a module from
/// its product's repository is a package taken by its version property (ThixClip.CloudModule, ThixContacts.CloudModule, ThixCalendar.CloudModule,
/// MatDo.CloudModule, MatNote.CloudModule, MatDrive.CloudModule, MatOffice.CloudModule, TapSale.CloudModule, MatFamily.CloudModule, MatStudy.CloudModule, MatHealth.CloudModule; docs/MODULES.md). A retired module of MatCloud's own (MatCloud.Apps.Drive, replaced by MatDrive's on
/// 12.12.2026) keeps only its tables, read only, until it is deleted: the module of its product moved their data at its first start.
/// </summary>
public static class InstalledModules
{
    public static void Install()
    {
        CloudModules.Install(new ClipModule(), new NoteModule(), new CalendarModule(), new MatDrive.CloudModule.DriveModule(), new ContactsModule(), new DoModule(),
            new MatOffice.CloudModule.OfficeModule(), new TapSale.CloudModule.SaleModule(), new MatFamily.CloudModule.FamilyModule(),
            new MatStudy.CloudModule.StudyModule(), new MatHealth.CloudModule.HealthModule());
        CloudModules.Retire(new MatCloud.Apps.Drive.DriveModule());
    }
}
