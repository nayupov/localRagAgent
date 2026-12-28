using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LocalRagAgent.Retrieval;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace LocalRagAgent.Ingestion;

/// <summary>
/// Создаёт коллекцию Qdrant и сохраняет в ней проиндексированные чанки.
/// </summary>
public sealed class Indexer
{
    public const string CollectionName = "knowledge";

    /// <summary>
    /// Размерность векторов модели nomic-embed-text.
    /// </summary>
    public const ulong DefaultVectorSize = 768;

    private readonly QdrantClient _client;
    private readonly Embedder _embedder;
    private readonly ulong _vectorSize;
    private readonly string _collectionName;

    /// <summary>
    /// Создаёт индексатор для коллекции <see cref="CollectionName"/>.
    /// </summary>
    /// <param name="client">Клиент Qdrant.</param>
    /// <param name="embedder">Генератор эмбеддингов для текста чанков.</param>
    /// <param name="vectorSize">Размерность векторов embedding-модели.</param>
    /// <param name="collectionName">Имя коллекции Qdrant. По умолчанию «knowledge».</param>
    public Indexer(
        QdrantClient client,
        Embedder embedder,
        ulong vectorSize = DefaultVectorSize,
        string collectionName = CollectionName)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(embedder);
        ArgumentException.ThrowIfNullOrWhiteSpace(collectionName);

        if (vectorSize == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(vectorSize),
                vectorSize,
                "Размерность вектора должна быть больше нуля.");
        }

        _client = client;
        _embedder = embedder;
        _vectorSize = vectorSize;
        _collectionName = collectionName;
    }

    /// <summary>
    /// Создаёт коллекцию <see cref="CollectionName"/> с косинусной метрикой,
    /// если она ещё не существует.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    public async Task EnsureCollectionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (await _client.CollectionExistsAsync(_collectionName, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var vectorParams = new VectorParams
        {
            Size = _vectorSize,
            Distance = Distance.Cosine,
        };

        await _client.CreateCollectionAsync(
            _collectionName,
            vectorParams,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Создаёт коллекцию при необходимости, получает эмбеддинги для каждого чанка
    /// и сохраняет точки в Qdrant.
    /// </summary>
    /// <param name="chunks">Чанки для индексации.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    public async Task UpsertAsync(IEnumerable<Chunk> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);

        var chunkList = new List<Chunk>();
        foreach (var chunk in chunks)
        {
            if (chunk is null)
            {
                throw new ArgumentException("Список чанков не должен содержать null.", nameof(chunks));
            }

            if (string.IsNullOrWhiteSpace(chunk.Text))
            {
                throw new ArgumentException("Текст чанка не должен быть пустым.", nameof(chunks));
            }

            if (string.IsNullOrWhiteSpace(chunk.Source))
            {
                throw new ArgumentException("Источник чанка не должен быть пустым.", nameof(chunks));
            }

            if (chunk.Page < 1)
            {
                throw new ArgumentException("Номер страницы чанка должен быть не меньше 1.", nameof(chunks));
            }

            if (chunk.Index < 0)
            {
                throw new ArgumentException("Индекс чанка не может быть отрицательным.", nameof(chunks));
            }

            chunkList.Add(chunk);
        }

        cancellationToken.ThrowIfCancellationRequested();
        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);

        if (chunkList.Count == 0)
        {
            return;
        }

        var points = new List<PointStruct>(chunkList.Count);

        foreach (var chunk in chunkList)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vector = await _embedder.EmbedAsync(chunk.Text, cancellationToken).ConfigureAwait(false);

            if ((ulong)vector.Length != _vectorSize)
            {
                throw new InvalidOperationException(
                    $"Размерность эмбеддинга ({vector.Length}) не совпадает с размерностью коллекции ({_vectorSize}).");
            }

            points.Add(new PointStruct
            {
                Id = CreatePointId(chunk),
                Vectors = vector,
                Payload =
                {
                    ["text"] = chunk.Text,
                    ["source"] = chunk.Source,
                    ["page"] = chunk.Page,
                    ["index"] = chunk.Index,
                },
            });
        }

        await _client.UpsertAsync(
            _collectionName,
            points,
            wait: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Формирует стабильный UUID точки из источника, страницы и индекса чанка.
    /// Повторная индексация того же чанка перезаписывает существующую точку.
    /// </summary>
    private static Guid CreatePointId(Chunk chunk)
    {
        var identity = string.Create(
            CultureInfo.InvariantCulture,
            $"{chunk.Source.Length}:{chunk.Source}|{chunk.Page}|{chunk.Index}");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));

        return new Guid(hash.AsSpan(0, 16));
    }
}
