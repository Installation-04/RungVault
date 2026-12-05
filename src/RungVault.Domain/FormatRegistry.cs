namespace RungVault.Domain;

public sealed record FileFormat(string Extension, string Manufacturer, string Family, bool IsText, bool Verified);

/// <summary>Known formats. Anything not listed is still accepted. Verified=false until checked against public vendor docs.</summary>
public static class FormatRegistry
{
    private static readonly FileFormat[] All =
    [
        new(".acd", "Rockwell", "Controller project", false, false),
        new(".l5x", "Rockwell", "Controller export (XML)", true, false),
        new(".l5k", "Rockwell", "Controller export (text)", true, false),
        new(".rss", "Rockwell", "RSLogix 500 project", false, false),
        new(".rsp", "Rockwell", "RSLogix Micro project", false, false),
        new(".mer", "Rockwell", "HMI application export", false, false),
        new(".apa", "Rockwell", "HMI application archive", false, false),
        new(".stu", "Schneider", "Control Expert archive", false, false),
        new(".sta", "Schneider", "Control Expert archive", false, false),
        new(".zef", "Schneider", "Control Expert export", false, false),
        new(".xef", "Schneider", "Control Expert export (XML)", true, false),
        new(".smbp", "Schneider", "Machine Expert Basic project", false, false),
        new(".project", "Schneider", "Project", false, false),
        new(".cxp", "Omron", "CX-Programmer project", false, false),
        new(".smc2", "Omron", "Sysmac Studio project", false, false),
        new(".cfg", "Generic", "Device configuration", true, false),
        new(".txt", "Generic", "Text configuration", true, false),
    ];

    public static FileFormat? Find(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext.StartsWith(".zap") && ext.Length > 4 && ext[4..].All(char.IsDigit))
            return new FileFormat(ext, "Siemens", "TIA Portal archive", false, false);
        return All.FirstOrDefault(f => f.Extension == ext);
    }
}
