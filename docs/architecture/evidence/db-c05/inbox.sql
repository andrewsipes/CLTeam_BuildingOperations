DECLARE @owner uniqueIdentifier = '10000000-0000-0000-0000-000000000001';
DECLARE @p int = 0;
DECLARE @p2 int = 25;

SELECT [n].[Id], [n].[At], [n].[Kind], [n].[Read], [n].[ResourceId], [n].[UserAccountId], [n].[Version]
FROM [Notifications] AS [n]
WHERE [n].[UserAccountId] = @owner
ORDER BY [n].[At] DESC, [n].[Id]
OFFSET @p ROWS FETCH NEXT @p2 ROWS ONLY
