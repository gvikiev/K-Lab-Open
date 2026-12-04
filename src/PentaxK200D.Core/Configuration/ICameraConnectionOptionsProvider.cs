namespace PentaxK200D.Core.Configuration;

/// <summary>Supplies the current connection options, read fresh on every call so Settings changes apply immediately.</summary>
public interface ICameraConnectionOptionsProvider
{
    CameraConnectionOptions GetCurrent();
}
