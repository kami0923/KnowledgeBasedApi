SELECT DocumentId,
       COUNT(*)            AS Chunks,
       MIN(CharacterCount) AS ShortestChunk,
       AVG(CharacterCount) AS AverageChunk,
       MAX(CharacterCount) AS LongestChunk
FROM DocumentChunks
GROUP BY DocumentId
ORDER BY DocumentId;