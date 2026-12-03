SELECT e.DocumentId,
       e.Name,
       e.ExpectedChunks,     ISNULL(a.Chunks, 0)  AS ActualChunks,
       e.ExpectedShortest,   a.Shortest           AS ActualShortest,
       e.ExpectedLongest,    a.Longest            AS ActualLongest,
       e.ExpectedTotalChars, a.TotalChars         AS ActualTotalChars,
       CASE WHEN a.Chunks     = e.ExpectedChunks
             AND a.Shortest   = e.ExpectedShortest
             AND a.Longest    = e.ExpectedLongest
             AND a.TotalChars = e.ExpectedTotalChars
            THEN 'OK' ELSE 'DIFFERENT' END AS Result
FROM (VALUES
        (18, 'needle-small',   18, 1025, 1468,  21596),
        (17, 'needle-medium', 123,  733, 1496, 151285),
        (16, 'needle-large',  307,  738, 1499, 383970),
        (15, 'needle-huge',   483,  725, 1499, 605408),
        (13, 'policy.txt',      1,  353,  353,    353)
     ) AS e(DocumentId, Name, ExpectedChunks, ExpectedShortest, ExpectedLongest, ExpectedTotalChars)
LEFT JOIN (
        SELECT DocumentId,
               COUNT(*)                            AS Chunks,
               MIN(CharacterCount)                 AS Shortest,
               MAX(CharacterCount)                 AS Longest,
               SUM(CAST(CharacterCount AS bigint)) AS TotalChars
        FROM DocumentChunks
        GROUP BY DocumentId
     ) AS a ON a.DocumentId = e.DocumentId
ORDER BY e.DocumentId DESC;