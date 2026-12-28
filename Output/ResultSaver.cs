using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using LocalRagAgent.Retrieval;

namespace LocalRagAgent.Output;

/// <summary>
/// Сохраняет результат RAG-анализа в JSON-файл.
/// </summary>
public sealed class ResultSaver
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _outputDirectory;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Полный путь к папке, в которую сохраняются результаты.
    /// </summary>
    public string OutputDirectory => _outputDirectory;

    /// <summary>
    /// Создаёт сохранитель результатов.
    /// </summary>
    /// <param name="outputDirectory">Папка для JSON-файлов. По умолчанию «Output».</param>
    /// <param name="timeProvider">Источник времени; по умолчанию системные часы UTC.</param>
    public ResultSaver(string outputDirectory = "Output", TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        _outputDirectory = Path.GetFullPath(outputDirectory);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Сохраняет запрос, найденный контекст, ответ модели и момент сохранения
    /// в новый JSON-файл в папке <see cref="OutputDirectory"/>.
    /// </summary>
    /// <param name="query">Исходный вопрос пользователя.</param>
    /// <param name="retrievedContexts">Найденные чанки с оценками релевантности.</param>
    /// <param name="analysis">Текст ответа модели.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Полный путь к созданному JSON-файлу.</returns>
    public async Task<string> SaveAsync(
        string query,
        IEnumerable<SearchHit> retrievedContexts,
        string analysis,
        CancellationToken cancellationToken = default)
    {
        var contexts = ValidateAndCopy(query, retrievedContexts, analysis);
        cancellationToken.ThrowIfCancellationRequested();

        var timestamp = _timeProvider.GetUtcNow().UtcDateTime;
        var document = CreateDocument(query, contexts, analysis, timestamp);

        Directory.CreateDirectory(_outputDirectory);

        var fileName = string.Create(
            CultureInfo.InvariantCulture,
            $"result-{timestamp:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.json");
        var filePath = Path.Combine(_outputDirectory, fileName);

        await WriteAsync(filePath, document, FileMode.CreateNew, cancellationToken).ConfigureAwait(false);
        return filePath;
    }

    /// <summary>
    /// Сохраняет результат в явно указанный JSON-файл. При необходимости создаёт
    /// родительскую папку; существующий файл перезаписывается.
    /// </summary>
    /// <param name="filePath">Путь к JSON-файлу результата.</param>
    /// <param name="query">Исходный вопрос пользователя.</param>
    /// <param name="retrievedContexts">Найденные чанки с оценками релевантности.</param>
    /// <param name="analysis">Текст ответа модели.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Полный путь к сохранённому JSON-файлу.</returns>
    public async Task<string> SaveToFileAsync(
        string filePath,
        string query,
        IEnumerable<SearchHit> retrievedContexts,
        string analysis,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var contexts = ValidateAndCopy(query, retrievedContexts, analysis);
        cancellationToken.ThrowIfCancellationRequested();

        var fullPath = Path.GetFullPath(filePath);
        if (Path.EndsInDirectorySeparator(fullPath) || Directory.Exists(fullPath))
        {
            throw new ArgumentException("Путь сохранения должен указывать на JSON-файл.", nameof(filePath));
        }

        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("Не удалось определить папку для сохранения результата.", nameof(filePath));
        }

        var timestamp = _timeProvider.GetUtcNow().UtcDateTime;
        var document = CreateDocument(query, contexts, analysis, timestamp);
        Directory.CreateDirectory(directory);

        await WriteAsync(fullPath, document, FileMode.Create, cancellationToken).ConfigureAwait(false);
        return fullPath;
    }

    private static List<SearchHit> ValidateAndCopy(
        string query,
        IEnumerable<SearchHit> retrievedContexts,
        string analysis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(retrievedContexts);
        ArgumentException.ThrowIfNullOrWhiteSpace(analysis);

        var contexts = new List<SearchHit>();
        foreach (var context in retrievedContexts)
        {
            if (context is null)
            {
                throw new ArgumentException(
                    "Список найденного контекста не должен содержать null.",
                    nameof(retrievedContexts));
            }

            contexts.Add(context);
        }

        return contexts;
    }

    private static ResultDocument CreateDocument(
        string query,
        IReadOnlyList<SearchHit> contexts,
        string analysis,
        DateTime timestamp)
    {
        return new ResultDocument(
            query,
            contexts.Select(context => new ResultContext(
                context.Text,
                context.Source,
                context.Page,
                context.Score)).ToArray(),
            analysis,
            timestamp);
    }

    private static async Task WriteAsync(
        string filePath,
        ResultDocument document,
        FileMode fileMode,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            filePath,
            fileMode,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await JsonSerializer.SerializeAsync(stream, document, SerializerOptions, cancellationToken).ConfigureAwait(false);
    }

    private sealed record ResultDocument(
        string Query,
        IReadOnlyList<ResultContext> RetrievedContexts,
        string Analysis,
        DateTime Timestamp);

    private sealed record ResultContext(string Text, string Source, int Page, float Score);
}
