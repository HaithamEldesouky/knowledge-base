namespace ITKnowledgeBase.Models;

/// <summary>
/// A stored embedding vector for one content item (Project/Solution/Script/TaskReport),
/// used by semantic search. One row per item (document-level). The vector is stored as
/// raw little-endian float32 bytes; <see cref="Dim"/> is its length. <see cref="TextHash"/>
/// lets the indexer skip items whose searchable text hasn't changed since last embed.
/// Not a content entity — no draft query filter applies; visibility is enforced when the
/// owning items are loaded back through EF.
/// </summary>
public class ContentEmbedding
{
    public int Id { get; set; }

    /// <summary>Content type: "Project" | "Solution" | "Script" | "TaskReport".</summary>
    public string EntityType { get; set; } = "";
    public int EntityId { get; set; }

    /// <summary>Embedding model id the vector was produced with (e.g. "all-MiniLM-L6-v2").</summary>
    public string Model { get; set; } = "";

    /// <summary>Vector length (e.g. 384).</summary>
    public int Dim { get; set; }

    /// <summary>The embedding as little-endian float32 bytes (Dim * 4 bytes).</summary>
    public byte[] Vector { get; set; } = Array.Empty<byte>();

    /// <summary>Hash of the source text the vector was built from — skip re-embedding when unchanged.</summary>
    public string TextHash { get; set; } = "";

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
