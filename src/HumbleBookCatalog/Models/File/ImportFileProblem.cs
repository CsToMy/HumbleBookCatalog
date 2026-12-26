namespace HumbleBookCatalog.Models.File;

internal enum ImportFileProblem
{
    None,
    NotExisting,
    WrongNameCharacters,
    WrongExtension,
}
