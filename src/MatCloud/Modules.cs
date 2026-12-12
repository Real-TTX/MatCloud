using MatCloud.Apps.Do;
using MatCloud.Apps.Drive;
using MatCloud.Core.Modules;
using MatNote.CloudModule;
using ThixCalendar.CloudModule;
using ThixClip.CloudModule;
using ThixContacts.CloudModule;

namespace MatCloud;

/// <summary>
/// The app modules of this build: one line per module. MatCloud's own modules are projects under src/Apps (no new one is written there); a module from
/// its product's repository is a package taken by its version property (ThixClip.CloudModule, ThixContacts.CloudModule, ThixCalendar.CloudModule, MatNote.CloudModule;
/// docs/MODULES.md).
/// </summary>
public static class InstalledModules
{
    public static void Install() => CloudModules.Install(new ClipModule(), new NoteModule(), new CalendarModule(), new DriveModule(), new ContactsModule(), new DoModule());
}
