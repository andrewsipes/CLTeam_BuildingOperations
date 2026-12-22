DECLARE @p int = 500;

SELECT TOP(@p) [o].[Id], [o].[CreatedAt], [o].[DeliveredAt], [o].[Key], [o].[Kind], [o].[RecipientId], [o].[ResourceId], [o].[Version]
FROM [Outbox] AS [o]
WHERE [o].[DeliveredAt] IS NULL
ORDER BY [o].[CreatedAt]
