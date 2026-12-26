namespace HumbleBookCatalog.Models.File;

internal enum DirectoryProblem
{
    None,
    NotExisting,
    NoPermissionToUse,
    IOError,
}
