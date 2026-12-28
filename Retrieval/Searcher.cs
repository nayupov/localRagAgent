using LocalRagAgent.Ingestion;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace LocalRagAgent.Retrieval;

/// <summary>
/// Выполняет семантический поиск по проиндексированным чанкам в Qdrant.
/// </summary>
public sealed class Searcher
{
    public const int DefaultLimit = 3;

    private readonly QdrantClient _client;
    private readonly Embedder _embedder;
    private readonly string _collectionName;

    /// <summary>
    /// Создаёт поисковик по коллекции <see cref="Indexer.CollectionName"/>.
    /// </summary>
    /// <param name="client">Клиент Qdrant.</param>
    /// <param name="embedder">Генератор эмбеддингов для поискового запроса.</param>
    /// <param name="collectionName">Имя коллекции Qdrant. По умолчанию «knowledge».</param>
    public Searcher(QdrantClient client, Embedder embedder, string collectionName = Indexer.CollectionName)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(embedder);
        ArgumentException.ThrowIfNullOrWhiteSpace(collectionName);

        _client = client;
        _embedder = embedder;
        _collectionName = collectionName;
    }

    /// <summary>
    /// Получает эмбеддинг запроса, ищет ближайшие точки в Qdrant
    /// и возвращает чанки в порядке убывания релевантности.
    /// </summary>
    /// <param name="query">Текст поискового запроса.</param>
    /// <param name="limit">Максимальное количество возвращаемых чанков. По умолчанию 3.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>До <paramref name="limit"/> наиболее релевантных чанков.</returns>
    /// <exception cref="ArgumentException">Запрос пуст или содержит только пробелы.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> не больше нуля.</exception>
    /// <exception cref="InvalidOperationException">Найденная точка не содержит корректных полей payload.</exception>
    public async Task<IReadOnlyList<Chunk>> SearchAsync(
        string query,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var scoredPoints = await SearchScoredPointsAsync(query, limit, cancellationToken).ConfigureAwait(false);

        var results = new List<Chunk>(scoredPoints.Count);
        foreach (var point in scoredPoints)
        {
            results.Add(MapToChunk(point));
        }

        return results;
    }

    /// <summary>
    /// Получает эмбеддинг запроса, ищет ближайшие точки в Qdrant
    /// и возвращает чанки вместе с оценкой релевантности.
    /// </summary>
    /// <param name="query">Текст поискового запроса.</param>
    /// <param name="limit">Максимальное количество возвращаемых результатов. По умолчанию 3.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>До <paramref name="limit"/> наиболее релевантных результатов в порядке убывания score.</returns>
    /// <exception cref="ArgumentException">Запрос пуст или содержит только пробелы.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> не больше нуля.</exception>
    /// <exception cref="InvalidOperationException">Найденная точка не содержит корректных полей payload.</exception>
    public async Task<IReadOnlyList<SearchHit>> SearchWithScoresAsync(
        string query,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var scoredPoints = await SearchScoredPointsAsync(query, limit, cancellationToken).ConfigureAwait(false);

        var results = new List<SearchHit>(scoredPoints.Count);
        foreach (var point in scoredPoints)
        {
            results.Add(new SearchHit(MapToChunk(point), point.Score));
        }

        return results;
    }

    private async Task<IReadOnlyList<ScoredPoint>> SearchScoredPointsAsync(
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(limit),
                limit,
                "Количество возвращаемых чанков должно быть больше нуля.");
        }

        var queryVector = await _embedder.EmbedAsync(query, cancellationToken).ConfigureAwait(false);

        // Qdrant.Client 1.21 помечает SearchAsync устаревшим в пользу QueryAsync.
        // Оставляем SearchAsync, поскольку этот метод требуется для поиска в проекте.
#pragma warning disable CS0618
        return await _client.SearchAsync(
            _collectionName,
            queryVector,
            limit: (ulong)limit,
            payloadSelector: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
#pragma warning restore CS0618
    }

    private static Chunk MapToChunk(ScoredPoint point)
    {
        var payload = point.Payload;

        if (!payload.TryGetValue("text", out var textValue) ||
            !textValue.HasStringValue ||
            string.IsNullOrWhiteSpace(textValue.StringValue))
        {
            throw InvalidPayload(point, "text", "непустую строку");
        }

        if (!payload.TryGetValue("source", out var sourceValue) ||
            !sourceValue.HasStringValue ||
            string.IsNullOrWhiteSpace(sourceValue.StringValue))
        {
            throw InvalidPayload(point, "source", "непустую строку");
        }

        if (!payload.TryGetValue("page", out var pageValue) ||
            !pageValue.HasIntegerValue ||
            pageValue.IntegerValue is < 1 or > int.MaxValue)
        {
            throw InvalidPayload(point, "page", $"целое число от 1 до {int.MaxValue}");
        }

        if (!payload.TryGetValue("index", out var indexValue) ||
            !indexValue.HasIntegerValue ||
            indexValue.IntegerValue is < 0 or > int.MaxValue)
        {
            throw InvalidPayload(point, "index", $"целое число от 0 до {int.MaxValue}");
        }

        return new Chunk(
            textValue.StringValue,
            sourceValue.StringValue,
            (int)pageValue.IntegerValue,
            (int)indexValue.IntegerValue);
    }

    private static InvalidOperationException InvalidPayload(ScoredPoint point, string field, string expected)
    {
        return new InvalidOperationException(
            $"Точка Qdrant {point.Id} содержит некорректное поле payload «{field}»: ожидается {expected}.");
    }
}
