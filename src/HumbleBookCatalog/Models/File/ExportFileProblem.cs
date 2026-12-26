namespace HumbleBookCatalog.Models.File;

internal enum ExportFileProblem
{
    None,
    Existing,
    NoPermissionToWrite,
    CouldNotCreated,
    WrongNameCharacters,
}
