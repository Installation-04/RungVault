namespace RungVault.Domain;

public sealed record FileFormat(string Extension, string Manufacturer, string Family, bool IsText, bool Verified);

/// <summary>Known formats. Anything not listed is still accepted. Verified=true only where the extension and family match public vendor documentation.</summary>
public static class FormatRegistry
{
    private static readonly FileFormat[] All =
    [
        new(".acd", "Rockwell", "Logix Designer project", false, true),
        new(".l5x", "Rockwell", "Logix Designer export (XML)", true, true),
        new(".l5k", "Rockwell", "Logix Designer export (text)", true, true),
        new(".rss", "Rockwell", "RSLogix 500 project", false, false),
        new(".rsp", "Rockwell", "RSLogix Micro project", false, false),
        new(".mer", "Rockwell", "HMI application export", false, false),
        new(".apa", "Rockwell", "HMI application archive", false, false),
        new(".stu", "Schneider", "Control Expert project", false, true),
        new(".sta", "Schneider", "Control Expert archive (compressed)", false, true),
        new(".zef", "Schneider", "Control Expert export (with global DTM configuration)", false, true),
        new(".xef", "Schneider", "Control Expert export (XML, no global DTM configuration)", true, true),
        new(".smbp", "Schneider", "Machine Expert Basic project", false, false),
        new(".project", "Schneider", "Project", false, false),
        new(".cxp", "Omron", "CX-Programmer project (compressed binary)", false, true),
        new(".smc2", "Omron", "Sysmac Studio project", false, true),
        // Drives (parameter backups). Verified only where the vendor's own documentation names the extension.
        new(".dcparamsbak", "ABB", "Drive Composer parameter backup", false, true),
        new(".dcsafety", "ABB", "Drive Composer safety backup", false, true),
        new(".wzp", "Yaskawa", "DriveWizard parameter file", false, true),
        new(".dwp", "Yaskawa", "DriveWizard project", false, true),
        new(".dsp", "Rockwell", "DriveExecutive parameter backup", false, false),
        new(".dno", "Rockwell", "Drive parameter file", false, false),
        new(".iuux", "Rockwell", "Connected Components Workbench device export", false, false),
        // Instrumentation (HART / FDT). No extension is claimed as verified: files are stored as-is and labelled only by the type.
        new(".pwp", "PACTware", "PACTware project (extension not confirmed)", false, false),
        new(".cfg", "Generic", "Device configuration", true, false),
        new(".txt", "Generic", "Text configuration", true, false),
    ];

    public static FileFormat? Find(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext.StartsWith(".zap") && ext.Length > 4 && ext[4..].All(char.IsDigit))
            return new FileFormat(ext, "Siemens", "TIA Portal archive", false, true);
        return All.FirstOrDefault(f => f.Extension == ext);
    }
}
