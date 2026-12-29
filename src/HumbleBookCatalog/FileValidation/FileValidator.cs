using HumbleBookCatalog.Models.File;
using System;
using System.IO;

namespace HumbleBookCatalog.FileValidation;

internal static class FileValidator
{
    /// <summary>
    /// Checks the given directory for usage.
    /// It can check the inport and export directories.
    /// </summary>
    /// <param name="directoryPath">Path for the directory to check.</param>
    /// <returns>
    /// <see cref="DirectoryProblem.None"/> if the directory exists
    /// and is writable; otherwise, the corresponding directory problem.
    /// </returns>
    public static DirectoryProblem ValidateDirectory(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            return DirectoryProblem.NotExisting;
        }

        try
        {
            string testFile = Path.Combine(directoryPath, Path.GetRandomFileName());
            using var stream = new FileStream(
                testFile,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);

            stream.WriteByte(0);
        }
        catch (UnauthorizedAccessException)
        {
            return DirectoryProblem.NoPermissionToUse;
        }
        catch (DirectoryNotFoundException)
        {
            return DirectoryProblem.NotExisting;
        }
        catch (IOException)
        {
            return DirectoryProblem.IOError;
        }

        return DirectoryProblem.None;
    }

    /// <summary>
    /// Validates whether an export file can be created in the specified directory.
    /// </summary>
    /// <param name="directoryPath">
    /// The path of the directory where the export file should be created.
    /// </param>
    /// <param name="fileName">
    /// The name of the export file, without a directory path.
    /// </param>
    /// <returns>
    /// <see cref="ExportFileProblem.None"/> if the file does not exist
    /// and the file name is valid; otherwise, the corresponding export file problem.
    /// </returns>
    public static ExportFileProblem ValidateExportFile(string directoryPath, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName is "." or ".." ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            fileName.Contains('/') ||
            fileName.Contains('\\'))
        {
            return ExportFileProblem.WrongNameCharacters;
        }

        if (File.Exists(Path.Combine(directoryPath, fileName)))
        {
            return ExportFileProblem.Existing;
        }

        return ExportFileProblem.None;
    }

    /// <summary>
    /// Validates whether the specified import file exists and can be read.
    /// </summary>
    /// <param name="directoryPath">
    /// The path of the directory containing the import file.
    /// </param>
    /// <param name="fileName">
    /// The name of the import file, without a directory path.
    /// </param>
    /// <returns>
    /// <see cref="ImportFileProblem.None"/> if the file exists,
    /// the file name is valid, and the file has the expected extension;
    /// otherwise, the corresponding import file problem.
    /// </returns>
    public static ImportFileProblem ValidateImportFile(string directoryPath, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName is "." or ".." ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            fileName.Contains('/') ||
            fileName.Contains('\\'))
        {
            return ImportFileProblem.WrongNameCharacters;
        }

        string importFilePath = Path.Combine(directoryPath, fileName);
        if (!File.Exists(importFilePath))
        {
            return ImportFileProblem.NotExisting;
        }

        if (!Path.HasExtension(fileName) ||
            !string.Equals(
                Path.GetExtension(fileName),
                ".html",
                StringComparison.OrdinalIgnoreCase))
        {
            return ImportFileProblem.WrongExtension;
        }

        return ImportFileProblem.None;
    }
}
