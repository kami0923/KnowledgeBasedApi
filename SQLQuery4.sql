SELECT c.DocumentId, COUNT(*) AS Vectors,
       MIN(DATALENGTH(e.Vector)) AS MinBytes, MAX(DATALENGTH(e.Vector)) AS MaxBytes
FROM ChunkEmbeddings e
JOIN DocumentChunks c ON c.Id = e.DocumentChunkId
GROUP BY c.DocumentId;
