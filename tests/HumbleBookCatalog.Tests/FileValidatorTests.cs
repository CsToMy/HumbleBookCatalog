using HumbleBookCatalog.FileValidation;
using HumbleBookCatalog.Models.File;
using System;
using System.IO;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class FileValidatorTests
{
    private string _testDirectory;

    [SetUp]
    public void SetUp()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            "TestDir_" + Guid.NewGuid().ToString());

        Directory.CreateDirectory(_testDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                _testDirectory,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
        }

        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }

    [Test]
    public void TestEmptyDirectoryPath()
    {
        var result = FileValidator.ValidateDirectory(string.Empty);
        Assert.That(result, Is.EqualTo(DirectoryProblem.NotExisting));
    }

    [Test]
    public void TestNullDirectoryPath()
    {
        var result = FileValidator.ValidateDirectory(null!);
        Assert.That(result, Is.EqualTo(DirectoryProblem.NotExisting));
    }

    [Test]
    public void TestNotExistingDirectoryPath()
    {
        var result = FileValidator.ValidateDirectory(Path.Combine(_testDirectory, "DOES_NOT_EXISTS"));
        Assert.That(result, Is.EqualTo(DirectoryProblem.NotExisting));
    }

    [Test]
    public void TestExistingDirectory()
    {
        var result = FileValidator.ValidateDirectory(_testDirectory);
        Assert.That(result, Is.EqualTo(DirectoryProblem.None));
    }

    [Test]
    public void TestDirectoryWithoutWritePermission()
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                _testDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserExecute);
            
            var result = FileValidator.ValidateDirectory(_testDirectory);
            Assert.That(result, Is.EqualTo(DirectoryProblem.NoPermissionToUse));
        }
        else
        {
            Assert.Ignore("This test is Linux-specific.");
        }
    }

    [Test]
    public void TestEmptyExportFileName()
    {
        var result = FileValidator.ValidateExportFile(_testDirectory, string.Empty);
        Assert.That(result, Is.EqualTo(ExportFileProblem.WrongNameCharacters));
    }

    [Test]
    public void TestWhitespaceExportFileName()
    {
        var result = FileValidator.ValidateExportFile(_testDirectory, "   ");
        Assert.That(result, Is.EqualTo(ExportFileProblem.WrongNameCharacters));
    }

    [TestCase(".")]
    [TestCase("..")]
    public void TestInvalidExportFileName(string fileName)
    {
        var result = FileValidator.ValidateExportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ExportFileProblem.WrongNameCharacters));
    }

    [TestCase("file/name.txt")]
    [TestCase("file\\name.txt")]
    public void TestExportFileNameWithDirectorySeparator(string fileName)
    {
        var result = FileValidator.ValidateExportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ExportFileProblem.WrongNameCharacters));
    }

    [Test]
    public void TestExistingExportFile()
    {
        const string fileName = "existing.csv";
        string filePath = Path.Combine(_testDirectory, fileName);

        File.Create(filePath).Dispose();

        var result = FileValidator.ValidateExportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ExportFileProblem.Existing));
    }

    [Test]
    public void TestValidExportFileName()
    {
        const string fileName = "export.csv";
        var result = FileValidator.ValidateExportFile(_testDirectory, fileName);

        Assert.That(result, Is.EqualTo(ExportFileProblem.None));
    }

    [Test]
    public void TestEmptyImportFileName()
    {
        var result = FileValidator.ValidateImportFile(_testDirectory, string.Empty);
        Assert.That(result, Is.EqualTo(ImportFileProblem.WrongNameCharacters));
    }

    [Test]
    public void TestWhitespaceImportFileName()
    {
        var result = FileValidator.ValidateImportFile(_testDirectory, "   ");
        Assert.That(result, Is.EqualTo(ImportFileProblem.WrongNameCharacters));
    }

    [TestCase(".")]
    [TestCase("..")]
    public void TestInvalidImportFileName(string fileName)
    {
        var result = FileValidator.ValidateImportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ImportFileProblem.WrongNameCharacters));
    }

    [TestCase("file/name.html")]
    [TestCase("file\\name.html")]
    public void TestImportFileNameWithDirectorySeparator(string fileName)
    {
        var result = FileValidator.ValidateImportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ImportFileProblem.WrongNameCharacters));
    }

    [Test]
    public void TestNotExistingImportFile()
    {
        var result = FileValidator.ValidateImportFile(_testDirectory, "missing.html");
        Assert.That(result, Is.EqualTo(ImportFileProblem.NotExisting));
    }

    [Test]
    public void TestNotExistingImportFileWithWrongExtension()
    {
        var result = FileValidator.ValidateImportFile(_testDirectory, "missing.txt");
        Assert.That(result, Is.EqualTo(ImportFileProblem.NotExisting));
    }

    [Test]
    public void TestExistingImportFileWithWrongExtension()
    {
        const string fileName = "document.txt";
        string filePath = Path.Combine(_testDirectory, fileName);

        File.Create(filePath).Dispose();

        var result = FileValidator.ValidateImportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ImportFileProblem.WrongExtension));
    }

    [TestCase("document.html")]
    [TestCase("document.HTML")]
    [TestCase("document.Html")]
    public void TestExistingImportFileWithValidExtension(string fileName)
    {
        string filePath = Path.Combine(_testDirectory, fileName);

        File.Create(filePath).Dispose();

        var result = FileValidator.ValidateImportFile(_testDirectory, fileName);
        Assert.That(result, Is.EqualTo(ImportFileProblem.None));
    }
}
