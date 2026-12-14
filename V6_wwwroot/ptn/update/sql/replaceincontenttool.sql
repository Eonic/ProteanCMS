-- 1. Preview matches first (no changes made, @Preview = 1 is the default)
EXEC dbo.spReplaceInContent
    @SearchText    = N'<manufacturer>Petzl',
    @ReplaceText   = N'<manufacturer>PETZL',
    @CaseSensitive = 0,
    @Preview       = 1;

-- Optional: restrict to specific content keys
EXEC dbo.spReplaceInContent
    @SearchText    = N'<manufacturer>Petzl',
    @ReplaceText   = N'<manufacturer>PETZL',
    @CaseSensitive = 0,
    @Preview       = 1,
    @ContentKeys   = N'1001,1002,1003';

-- 2. Once the preview result set looks correct, run for real with @Preview = 0
EXEC dbo.spReplaceInContent
    @SearchText    = N'<manufacturer>Petzl',
    @ReplaceText   = N'<manufacturer>PETZL',
    @CaseSensitive = 0,
    @Preview       = 0;