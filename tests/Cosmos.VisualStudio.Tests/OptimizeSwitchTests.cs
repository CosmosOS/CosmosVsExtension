using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cosmos.VisualStudio.Core;
using Xunit;

namespace Cosmos.VisualStudio.Tests
{
    public class OptimizeSwitchTests
    {
        private const string DebugOff = "<CosmosOptimize Condition=\"'$(Configuration)' == 'Debug'\">false</CosmosOptimize>";

        private static string Project(params string[] properties) =>
            string.Join("\n", new[] { "<Project Sdk=\"Cosmos.Sdk/3.0.111\">", "  <PropertyGroup>", "    <OutputType>Exe</OutputType>" }
                .Concat(properties.Select(p => "    " + p))
                .Concat(new[] { "  </PropertyGroup>", "</Project>", "" }));

        [Theory]
        [InlineData("\n")]
        [InlineData("\r\n")]
        public void OffIsWrittenForDebugOnlyAndOnAgainLeavesTheFileAsItWas(string newline)
        {
            string before = Project().Replace("\n", newline);

            string off = OptimizeSwitch.Write(before, false);

            Assert.Contains(newline + "    " + DebugOff + newline, off);
            Assert.False(OptimizeSwitch.Read(off));
            Assert.Equal(before, OptimizeSwitch.Write(off, true));
        }

        [Fact]
        public void TheFormsWrittenByHandAreReadAndKept()
        {
            string inGroup = Project().Replace("</Project>",
                "  <PropertyGroup Condition=\"'$(Configuration)' == 'Debug'\">\n    <CosmosOptimize>false</CosmosOptimize>\n  </PropertyGroup>\n</Project>");
            foreach (string byHand in new[] { inGroup, Project("<CosmosOptimize>false</CosmosOptimize>"), Project("<CosmosOptimize> False </CosmosOptimize>") })
            {
                Assert.False(OptimizeSwitch.Read(byHand));
                Assert.Equal(byHand, OptimizeSwitch.Write(byHand, false));
                Assert.DoesNotContain("CosmosOptimize", OptimizeSwitch.Write(byHand, true));
            }
        }

        [Fact]
        public void AnExplicitTrueDoesNotWinOverOff()
        {
            string on = Project("<CosmosOptimize>true</CosmosOptimize>");

            Assert.True(OptimizeSwitch.Read(on));
            Assert.Equal(on, OptimizeSwitch.Write(on, true));
            Assert.Equal(OptimizeSwitch.Write(Project(), false), OptimizeSwitch.Write(on, false));
        }

        [Fact]
        public void TheSettingGoesThroughTheProjectFile()
        {
            using var dir = new TempDir();
            string csproj = dir.Write("K/K.csproj", Project("<TargetFramework>net10.0</TargetFramework>"));
            ProjectProperties props = ProjectConfig.Parse(csproj);
            Assert.True(props.OptimizeDebug);

            // Saved twice, as each edit in the window does.
            props.OptimizeDebug = false;
            ProjectConfig.Save(csproj, props);
            ProjectConfig.Save(csproj, props);

            Assert.Single(Regex.Matches(File.ReadAllText(csproj), Regex.Escape(DebugOff)));
            Assert.False(ProjectConfig.Parse(csproj).OptimizeDebug);

            props.OptimizeDebug = true;
            ProjectConfig.Save(csproj, props);
            Assert.DoesNotContain("CosmosOptimize", File.ReadAllText(csproj));
        }
    }
}
