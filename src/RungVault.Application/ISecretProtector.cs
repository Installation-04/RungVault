namespace RungVault.Application;

/// <summary>Protects small secrets (the device token) at rest with keys that stay on this installation.</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string protectedText);
}
