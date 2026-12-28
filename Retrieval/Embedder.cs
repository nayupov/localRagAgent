using OllamaSharp;

namespace LocalRagAgent.Retrieval;

/// <summary>
/// Получает эмбеддинги текста через API Ollama.
/// </summary>
public sealed class Embedder : IDisposable
{
    public const string DefaultModel = "nomic-embed-text";
    public const string DefaultEndpoint = "http://localhost:11434";

    private readonly OllamaApiClient _client;
    private readonly bool _ownsClient;

    /// <summary>
    /// Имя модели, используемой для получения эмбеддингов.
    /// </summary>
    public string Model => _client.SelectedModel;

    /// <summary>
    /// Создаёт экземпляр для обращения к локальному серверу Ollama.
    /// </summary>
    /// <param name="endpoint">Адрес сервера Ollama.</param>
    /// <param name="model">Имя embedding-модели.</param>
    public Embedder(string endpoint = DefaultEndpoint, string model = DefaultModel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException(
                "Адрес Ollama должен быть абсолютным HTTP- или HTTPS-адресом.",
                nameof(endpoint));
        }

        _client = new OllamaApiClient(uri, model);
        _ownsClient = true;
    }

    /// <summary>
    /// Создаёт экземпляр с заранее настроенным клиентом Ollama.
    /// Переданный клиент не освобождается при вызове <see cref="Dispose"/>.
    /// </summary>
    /// <param name="client">Клиент Ollama с выбранной embedding-моделью.</param>
    public Embedder(OllamaApiClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        _client = client;
        _ownsClient = false;
    }

    /// <summary>
    /// Возвращает вектор эмбеддинга для переданного текста.
    /// </summary>
    /// <param name="text">Текст, который нужно преобразовать в вектор.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Вектор эмбеддинга.</returns>
    /// <exception cref="ArgumentException">Текст пуст или содержит только пробелы.</exception>
    /// <exception cref="InvalidOperationException">Ollama вернула ответ без вектора эмбеддинга.</exception>
    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var response = await _client.EmbedAsync(text, cancellationToken).ConfigureAwait(false);
        var embeddings = response.Embeddings;

        if (embeddings is null || embeddings.Count != 1 || embeddings[0] is not { Length: > 0 } embedding)
        {
            throw new InvalidOperationException(
                "Ollama вернула неожиданный ответ: ожидался ровно один непустой вектор эмбеддинга.");
        }

        return embedding;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }
}
