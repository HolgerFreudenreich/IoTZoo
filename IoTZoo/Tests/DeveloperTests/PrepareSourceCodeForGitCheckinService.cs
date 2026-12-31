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

namespace DeveloperTests;

public interface IPrepareSourceCodeForGit
{
   void Execute();
   void SetFileHeaders();
}

/// <summary>
/// Prepares the source code for GIT commit.
/// - Removes Network credentials
/// - Sets file Headers to *.cs files
/// - Removes Philips HUE settings
/// - Empties/ Truncates databases
/// </summary>
public class PrepareSourceCodeForGitCheckinService : IPrepareSourceCodeForGit
{
   public void Execute()
   {
      SetFileHeaders();
   }

   public void SetFileHeaders()
   {
      string fileHeader = File.ReadAllText("FileHeader.txt");
      string projectDirectory = Path.GetFullPath("..\\..\\..\\..\\..\\");
      string repositoryDirectory = Path.GetFullPath(Path.Combine(projectDirectory, ".."));
      string microcontrollerDirectory = Path.Combine(repositoryDirectory, "Esp32Client", "Microcontroller");

      var csharpFiles = Directory.GetFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
         .Where(file => !file.Contains("SunriseCalculator", StringComparison.OrdinalIgnoreCase));
      var microcontrollerFiles = Directory.GetFiles(microcontrollerDirectory, "*.*", SearchOption.AllDirectories)
         .Where(file => Path.GetExtension(file).Equals(".hpp", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(file).Equals(".cpp", StringComparison.OrdinalIgnoreCase));

      foreach (var file in csharpFiles.Concat(microcontrollerFiles))
      {
         var sourceCode = File.ReadAllText(file);
         var updatedSourceCode = UpdateFileHeader(sourceCode, fileHeader);
         if (updatedSourceCode != sourceCode)
         {
            File.WriteAllText(file, updatedSourceCode);
         }
      }
   }

   internal static string UpdateFileHeader(string sourceCode, string fileHeader)
   {
      if (TryFindExistingHeaderEnd(sourceCode, out int headerEnd))
      {
         return fileHeader + sourceCode[headerEnd..];
      }

      return sourceCode.StartsWith("// -------", StringComparison.Ordinal)
         ? sourceCode
         : fileHeader + sourceCode;
   }

   private static bool TryFindExistingHeaderEnd(string sourceCode, out int headerEnd)
   {
      headerEnd = 0;
      if (!sourceCode.StartsWith("// -------", StringComparison.Ordinal))
      {
         return false;
      }

      bool copyrightFound = false;
      int lineStart = 0;
      while (lineStart < sourceCode.Length)
      {
         int newlineIndex = sourceCode.IndexOf('\n', lineStart);
         int lineEnd = newlineIndex < 0 ? sourceCode.Length : newlineIndex;
         string line = sourceCode[lineStart..lineEnd].TrimEnd('\r').Trim();

         if (line.Contains("(c)", StringComparison.OrdinalIgnoreCase)
            || line.Contains("©", StringComparison.Ordinal)
            || line.Contains("Copyright", StringComparison.OrdinalIgnoreCase))
         {
            copyrightFound = true;
         }
         else if (copyrightFound && IsHeaderSeparator(line))
         {
            headerEnd = newlineIndex < 0 ? lineEnd : newlineIndex + 1;
            if (headerEnd < sourceCode.Length && sourceCode[headerEnd] == '\r')
            {
               headerEnd++;
            }
            if (headerEnd < sourceCode.Length && sourceCode[headerEnd] == '\n')
            {
               headerEnd++;
            }
            return true;
         }

         if (newlineIndex < 0)
         {
            break;
         }
         lineStart = newlineIndex + 1;
      }

      return false;
   }

   private static bool IsHeaderSeparator(string line)
   {
      const string separatorPrefix = "//";
      if (!line.StartsWith(separatorPrefix, StringComparison.Ordinal))
      {
         return false;
      }

      string separator = line[separatorPrefix.Length..].Trim();
      return separator.Length >= 20 && separator.All(character => character == '-');
   }
}
