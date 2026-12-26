namespace HumbleBookCatalog.Models.File;

internal enum ImportFileProblem
{
    None,
    NotExisting,
    NoPermissionToRead,
    WrongNameCharacters,
    WrongExtension,
}
