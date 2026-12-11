using System.IO;

namespace Flafyo.Desktop;

internal static class AppLog
{
    private static readonly object OcrLogGate = new();
    private const long MaxOcrLogBytes = 1_500_000;

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(UserData.Dir);
            File.AppendAllText(UserData.ErrorLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch { }
    }

    /// <summary>Writes OCR diagnostics separately from exceptions, with a bounded rolling file size.</summary>
    public static void WriteOcr(string message)
    {
        try
        {
            Directory.CreateDirectory(UserData.Dir);
            lock (OcrLogGate)
            {
                if (File.Exists(UserData.OcrLog) && new FileInfo(UserData.OcrLog).Length >= MaxOcrLogBytes)
                {
                    File.Copy(UserData.OcrLog, UserData.OcrLog + ".previous", overwrite: true);
                    File.WriteAllText(UserData.OcrLog, string.Empty);
                }

                File.AppendAllText(
                    UserData.OcrLog,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}",
                    System.Text.Encoding.UTF8);
            }
        }
        catch { }
    }

    public static void Write(Exception ex) => Write(ex.ToString());
}
