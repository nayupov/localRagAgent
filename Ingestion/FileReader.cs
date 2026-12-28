namespace LocalRagAgent.Ingestion;

/// <summary>
/// Читает текстовые документы форматов .txt и .md.
/// </summary>
public sealed class FileReader
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt",
        ".md",
    };

    /// <summary>
    /// Асинхронно читает содержимое файла .txt или .md.
    /// </summary>
    /// <param name="filePath">Путь к файлу.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Полный текст файла.</returns>
    /// <exception cref="ArgumentException">Путь пуст или содержит только пробелы.</exception>
    /// <exception cref="NotSupportedException">Расширение файла не поддерживается.</exception>
    public async Task<string> ReadAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var extension = Path.GetExtension(filePath);
        if (!SupportedExtensions.Contains(extension))
        {
            throw new NotSupportedException(
                $"Расширение «{extension}» не поддерживается. Допустимые расширения: .txt, .md.");
        }

        return await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
    }
}
