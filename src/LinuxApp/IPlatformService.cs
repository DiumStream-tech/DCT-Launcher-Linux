namespace DctLauncher;

/// <summary>OS services used by the shared command bridge.</summary>
public interface IPlatformService
{
    string ProductVersion { get; }
    bool CanSelfUpdate { get; }
    string? PickFolder(string title, string? initialDirectory);
    string? PickZip(string title);
    void SetClipboard(string text);
    void Open(string target);
    void Exit();
    void StartUpdate(string downloadedFile, string[] args);
}
