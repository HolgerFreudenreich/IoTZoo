// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ /
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2027 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using DeveloperTests;

namespace UnitTests;

public class PrepareSourceCodeForGitCheckinServiceTests
{
    [Fact]
    public void UpdatesExistingHeaderAndKeepsAdditionalHeaderText()
    {
        const string oldHeader = "// ------------------------------\r\n// Old IoT Zoo header (c) 2025 Example under MIT license\r\n// ------------------------------\r\n// Additional file-specific description.\r\n\r\n";
        const string newHeader = "// New IoT Zoo header\r\n\r\n";
        const string source = oldHeader + "using System;\r\n";

        string updated = PrepareSourceCodeForGitCheckinService.UpdateFileHeader(source, newHeader);

        Assert.StartsWith(newHeader, updated);
        Assert.Contains("// Additional file-specific description.", updated);
        Assert.Contains("using System;", updated);
        Assert.Equal(1, updated.Split("// Additional file-specific description.").Length - 1);
    }

    [Fact]
    public void AddsHeaderWhenSourceDoesNotHaveOne()
    {
        const string header = "// New IoT Zoo header\r\n\r\n";
        const string source = "using System;\r\n";

        Assert.Equal(header + source, PrepareSourceCodeForGitCheckinService.UpdateFileHeader(source, header));
    }

    [Fact]
    public void LeavesUnknownExistingHeaderUntouched()
    {
        const string header = "// New IoT Zoo header\r\n\r\n";
        const string source = "// ------------------------------\r\n// An unrecognized existing header\r\nusing System;\r\n";

        Assert.Equal(source, PrepareSourceCodeForGitCheckinService.UpdateFileHeader(source, header));
    }
}
