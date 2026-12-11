namespace DocuPulse.Infrastructure.Configuration;

public static class EnvFileLoader
{
 
    public static void LoadIfPresent(string? startDirectory = null)
    {
        string? envPath = FindEnvFile(startDirectory ?? Directory.GetCurrentDirectory())
            ?? FindEnvFile(AppContext.BaseDirectory);

        if (envPath is null)
        {
            return;
        }

        foreach (string rawLine in File.ReadAllLines(envPath))
        {
            string line = rawLine.Trim();

            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            {
                continue;
            }

            int separatorIndex = line.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            string key = line[..separatorIndex].Trim();
            string value = line[(separatorIndex + 1)..].Trim();

            // Çift veya tek tırnak içine alınmış değerleri temizle
            if (value.Length >= 2 &&
                ((value.StartsWith('"') && value.EndsWith('"')) ||
                 (value.StartsWith('\'') && value.EndsWith('\''))))
            {
                value = value[1..^1];
            }

            // Docker veya işletim sistemi tarafından zaten verilmiş değerleri ASLA ezme
            if (Environment.GetEnvironmentVariable(key) is null)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    private static string? FindEnvFile(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}