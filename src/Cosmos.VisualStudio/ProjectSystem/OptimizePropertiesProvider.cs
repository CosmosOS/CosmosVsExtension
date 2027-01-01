using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading.Tasks;
using Cosmos.VisualStudio.Core;
using Microsoft.Build.Construction;
using Microsoft.VisualStudio.ProjectSystem;
using Microsoft.VisualStudio.ProjectSystem.Properties;
using Microsoft.VisualStudio.Threading;

namespace Cosmos.VisualStudio.ProjectSystem
{
    /// <summary>
    /// The <see cref="KernelPropertyPages.OptimizePersistence"/> data source: <c>CosmosOptimize</c>
    /// for the Debug configuration alone. The project file source of the project system would
    /// write it for every configuration, Release included, unless the user varies it by hand.
    /// </summary>
    [Export(KernelPropertyPages.OptimizePersistence, typeof(IProjectPropertiesProvider))]
    [Export(typeof(IProjectPropertiesProvider))]
    [ExportMetadata("Name", KernelPropertyPages.OptimizePersistence)]
    [AppliesTo(KernelPropertyPages.Capability)]
    internal sealed class OptimizePropertiesProvider : IProjectPropertiesProvider
    {
        private readonly UnconfiguredProject project;
        private readonly IProjectLockService lockService;

        [ImportingConstructor]
        public OptimizePropertiesProvider(UnconfiguredProject project, IProjectLockService lockService)
        {
            this.project = project;
            this.lockService = lockService;
        }

        public string DefaultProjectPath => project.FullPath;

#pragma warning disable CS0067 // Nothing in the project system listens to these for a custom source.
        public event AsyncEventHandler<ProjectPropertyChangedEventArgs> ProjectPropertyChanging;
        public event AsyncEventHandler<ProjectPropertyChangedEventArgs> ProjectPropertyChangedOnWriter;
        public event AsyncEventHandler<ProjectPropertyChangedEventArgs> ProjectPropertyChanged;
#pragma warning restore CS0067

        public IProjectProperties GetCommonProperties() => new OptimizeProperties(project, lockService);

        // The setting belongs to the project as a whole: there is none per item.
        public IProjectProperties GetItemTypeProperties(string itemType) => GetCommonProperties();

        public IProjectProperties GetItemProperties(string itemType, string item) => item == null ? GetCommonProperties() : null;

        public IProjectProperties GetProperties(string file, string itemType, string item) =>
            string.IsNullOrEmpty(file) || string.Equals(file, project.FullPath, StringComparison.OrdinalIgnoreCase)
                ? GetItemProperties(itemType, item)
                : null;
    }

    internal sealed class OptimizeProperties : IProjectProperties, IProjectPropertiesContext
    {
        private readonly UnconfiguredProject project;
        private readonly IProjectLockService lockService;

        public OptimizeProperties(UnconfiguredProject project, IProjectLockService lockService)
        {
            this.project = project;
            this.lockService = lockService;
        }

        public IProjectPropertiesContext Context => this;
        public string FileFullPath => File;
        public PropertyKind PropertyKind => PropertyKind.PropertyGroup;

        public bool IsProjectFile => true;
        public string File => project.FullPath;
        public string ItemType => null;
        public string ItemName => null;

        public Task<IEnumerable<string>> GetPropertyNamesAsync() =>
            Task.FromResult<IEnumerable<string>>(new[] { OptimizeSwitch.Property });

        public async Task<IEnumerable<string>> GetDirectPropertyNamesAsync() =>
            await IsValueInheritedAsync(OptimizeSwitch.Property) ? Enumerable.Empty<string>() : new[] { OptimizeSwitch.Property };

        // What the file says for Debug, whichever configuration is active.
        public Task<string> GetEvaluatedPropertyValueAsync(string propertyName) => GetUnevaluatedPropertyValueAsync(propertyName);

        public Task<string> GetUnevaluatedPropertyValueAsync(string propertyName) =>
            lockService.ReadLockAsync(async access => Value(await access.GetProjectXmlAsync(project.FullPath)));

        public async Task<bool> IsValueInheritedAsync(string propertyName) =>
            await GetUnevaluatedPropertyValueAsync(propertyName) == "true";

        public Task SetPropertyValueAsync(string propertyName, string unevaluatedPropertyValue, IReadOnlyDictionary<string, string> dimensionalConditions = null) =>
            WriteAsync(!string.Equals(unevaluatedPropertyValue, "false", StringComparison.OrdinalIgnoreCase));

        public Task DeletePropertyAsync(string propertyName, IReadOnlyDictionary<string, string> dimensionalConditions = null) => WriteAsync(true);

        public Task DeleteDirectPropertiesAsync() => WriteAsync(true);

        private Task WriteAsync(bool optimize) =>
            lockService.WriteLockAsync(async access =>
            {
                await access.CheckoutAsync(project.FullPath);
                Write(await access.GetProjectXmlAsync(project.FullPath), optimize);
            });

        private static string Value(ProjectRootElement xml) => xml.Properties.Any(IsOff) ? "false" : "true";

        private static bool IsOff(ProjectPropertyElement property) =>
            IsOptimize(property) && string.Equals(property.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase);

        private static bool IsOptimize(ProjectPropertyElement property) =>
            string.Equals(property.Name, OptimizeSwitch.Property, StringComparison.OrdinalIgnoreCase);

        /// <summary><see cref="OptimizeSwitch.Write"/>, on the project Visual Studio has loaded.</summary>
        internal static void Write(ProjectRootElement xml, bool optimize)
        {
            if (Value(xml) == (optimize ? "true" : "false"))
            {
                return;
            }
            foreach (ProjectPropertyElement property in xml.Properties.Where(optimize ? IsOff : IsOptimize).ToList())
            {
                property.Parent.RemoveChild(property);
            }
            if (!optimize)
            {
                ProjectPropertyElement off = xml.CreatePropertyElement(OptimizeSwitch.Property);
                off.Value = "false";
                off.Condition = OptimizeSwitch.DebugCondition;
                (xml.PropertyGroups.FirstOrDefault() ?? xml.AddPropertyGroup()).AppendChild(off);
            }
        }
    }
}
