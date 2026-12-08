using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Avalonia;
using Avalonia.Threading;
using Parergon.App.Models.Diagnostics;
using Parergon.Updates;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class ArchitectureDependencyGuardTests
{
    private static readonly string[] PureServiceNamespaces =
    [
        "Parergon.App.Services.Configuration",
        "Parergon.App.Services.Diagnostics",
        "Parergon.App.Services.Exporting",
        "Parergon.App.Services.Fonts",
        "Parergon.App.Services.Templates.Documents",
        "Parergon.App.Services.Templates.Documents.Compact",
        "Parergon.App.Services.Templates.Gallery",
        "Parergon.App.Services.Templates.Studio",
    ];

    /// <summary>
    /// 存量 Services 层中明确承担 Avalonia UI / WriteableBitmap / Geometry 桥接职责的类型白名单。
    /// 除下列桥接类外，Services 层其余所有类型（含 LogoRegistry、ImageService、ExifToolProcess、
    /// ContainerLayoutEngine、ApplicationDataPaths 等）一律禁止新增任何 Avalonia 依赖。
    /// </summary>
    private static readonly HashSet<string> AllowedAvaloniaServiceBridgeTypes = new(StringComparer.Ordinal)
    {
        "Parergon.App.Services.Appearance.ThemeService",
        "Parergon.App.Services.Images.ThumbnailCache",
        "Parergon.App.Services.Images.ThumbnailLease",
        "Parergon.App.Services.Images.ThumbnailScheduler",
        "Parergon.App.Services.Localization.LocalizationService",
        "Parergon.App.Services.Logos.LogoVectorImage",
        "Parergon.App.Services.Logos.LogoVectorShape",
        "Parergon.App.Services.Native.ContainerNativeRenderer",
        "Parergon.App.Services.Native.NativePreviewFrameBitmapBridge",
        "Parergon.App.Services.Native.NativeThumbnailBitmapRenderer",
        "Parergon.App.Services.Rendering.GalleryTemplateRenderService",
        "Parergon.App.Services.Rendering.PreviewResolutionEvaluator",
        "Parergon.App.Services.Rendering.PreviewViewportTransformCalculator",
        "Parergon.App.Services.Rendering.TemplateAutomaticForegroundResolver",
        "Parergon.App.Services.Rendering.TemplatePreviewResult",
        "Parergon.App.Services.Rendering.TemplatePreviewService",
        "Parergon.App.Services.Templates.LibraryThumbnailService",
        "Parergon.App.Services.Templates.TemplatePreviewGenerationService",
        "Parergon.App.Services.Templates.UserTemplateThumbnailStore",
    };

    private static readonly string[] UiLayerNamespacePrefixes =
    [
        "Parergon.App.ViewModels",
        "Parergon.App.Views",
        "Parergon.App.Themes",
        "Parergon.App.Converters",
    ];

    /// <summary>
    /// 存量 Models 层反向引用 Services 层的棘轮（ratchet）白名单：
    /// 禁止新增任何 Models -> Services 引用；后续每解除一处反向依赖，必须同步缩减该白名单。
    /// </summary>
    private static readonly HashSet<string> AllowedModelToServiceDependencyTypes = new(StringComparer.Ordinal)
    {
        "Parergon.App.Models.Configuration.AppearanceConfiguration",
        "Parergon.App.Models.Configuration.StoredCustomTheme",
        "Parergon.App.Models.Native.ManagedNativePreviewFrame",
        "Parergon.App.Models.Native.ManagedNativePreviewProxy",
        "Parergon.App.Models.Templates.Studio.StudioDraft",
    };

    [Fact]
    public void Models_layer_has_zero_il_references_to_avalonia_or_ui_layers()
    {
        var report = IlAssemblyDependencyScanner.Scan(typeof(DiagnosticEntry).Assembly.Location);
        var modelTypes = report.Types
            .Where(type => IsInNamespaceTree(type.Namespace, "Parergon.App.Models"))
            .ToArray();

        Assert.True(
            modelTypes.Length >= 60,
            $"Expected to scan at least 60 root types in Parergon.App.Models.*, actual {modelTypes.Length}.");

        var violations = new List<string>();
        foreach (var type in modelTypes)
        {
            foreach (var ext in type.ExternalReferences.Where(IsUiFrameworkAssembly))
            {
                violations.Add($"{type.FullName} -> [{ext.AssemblyName}] {ext.FullTypeName}");
            }

            foreach (var local in type.InternalReferences.Where(target =>
                         IsInAnyNamespaceTree(target.Namespace, UiLayerNamespacePrefixes)))
            {
                violations.Add($"{type.FullName} -> {local.FullTypeName}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Parergon.App.Models.* must remain 100% UI-framework-free and never reference UI namespaces:\n"
            + string.Join("\n", violations.OrderBy(item => item, StringComparer.Ordinal)));
    }

    [Fact]
    public void Models_layer_restricts_service_references_to_ratchet_allowlist()
    {
        var report = IlAssemblyDependencyScanner.Scan(typeof(DiagnosticEntry).Assembly.Location);
        var modelTypes = report.Types
            .Where(type => IsInNamespaceTree(type.Namespace, "Parergon.App.Models"))
            .ToArray();

        Assert.True(
            modelTypes.Length >= 60,
            $"Expected to scan at least 60 root types in Parergon.App.Models.*, actual {modelTypes.Length}.");

        var observedModelToService = new HashSet<string>(StringComparer.Ordinal);
        var violations             = new List<string>();

        foreach (var type in modelTypes)
        {
            var serviceRefs = type.InternalReferences
                .Where(target => IsInNamespaceTree(target.Namespace, "Parergon.App.Services"))
                .ToArray();
            if (serviceRefs.Length == 0)
            {
                continue;
            }

            observedModelToService.Add(type.FullName);
            if (!AllowedModelToServiceDependencyTypes.Contains(type.FullName))
            {
                foreach (var target in serviceRefs)
                {
                    violations.Add($"{type.FullName} -> {target.FullTypeName}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Models types gained unexpected IL references to Parergon.App.Services.*:\n"
            + string.Join("\n", violations.OrderBy(item => item, StringComparer.Ordinal)));

        var staleAllowlistEntries = AllowedModelToServiceDependencyTypes
            .Except(observedModelToService, StringComparer.Ordinal)
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            staleAllowlistEntries.Length == 0,
            "AllowedModelToServiceDependencyTypes contains types that no longer reference Services; shrink the ratchet allowlist:\n"
            + string.Join("\n", staleAllowlistEntries));
    }

    [Fact]
    public void Pure_service_namespaces_have_zero_il_references_to_avalonia()
    {
        var report = IlAssemblyDependencyScanner.Scan(typeof(DiagnosticEntry).Assembly.Location);

        foreach (var pureNamespace in PureServiceNamespaces)
        {
            var matching = report.Types
                .Where(type => string.Equals(type.Namespace, pureNamespace, StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(matching);
        }

        var violations = new List<string>();
        foreach (var type in report.Types.Where(t =>
                     PureServiceNamespaces.Contains(t.Namespace, StringComparer.Ordinal)))
        {
            foreach (var ext in type.ExternalReferences.Where(IsUiFrameworkAssembly))
            {
                violations.Add($"{type.FullName} -> [{ext.AssemblyName}] {ext.FullTypeName}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Pure service namespaces must not reference Avalonia or Semi.Avalonia:\n"
            + string.Join("\n", violations.OrderBy(item => item, StringComparer.Ordinal)));
    }

    [Fact]
    public void Services_layer_restricts_avalonia_to_explicit_bridges_and_does_not_depend_on_views_or_viewmodels()
    {
        var report = IlAssemblyDependencyScanner.Scan(typeof(DiagnosticEntry).Assembly.Location);
        var serviceTypes = report.Types
            .Where(type => IsInNamespaceTree(type.Namespace, "Parergon.App.Services"))
            .ToArray();

        Assert.True(
            serviceTypes.Length >= 100,
            $"Expected to scan at least 100 root types in Parergon.App.Services.*, actual {serviceTypes.Length}.");

        var avaloniaViolations = new List<string>();
        var layerViolations    = new List<string>();
        var observedBridges    = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in serviceTypes)
        {
            var uiFrameworkRefs = type.ExternalReferences.Where(IsUiFrameworkAssembly).ToArray();
            if (uiFrameworkRefs.Length > 0)
            {
                observedBridges.Add(type.FullName);
            }

            if (!AllowedAvaloniaServiceBridgeTypes.Contains(type.FullName))
            {
                foreach (var ext in uiFrameworkRefs)
                {
                    avaloniaViolations.Add($"{type.FullName} -> [{ext.AssemblyName}] {ext.FullTypeName}");
                }
            }

            if (!string.Equals(type.FullName, "Parergon.App.Services.ServiceCollectionExtensions",
                    StringComparison.Ordinal))
            {
                foreach (var local in type.InternalReferences.Where(target =>
                             IsInAnyNamespaceTree(target.Namespace, UiLayerNamespacePrefixes)))
                {
                    layerViolations.Add($"{type.FullName} -> {local.FullTypeName}");
                }
            }
        }

        Assert.True(
            avaloniaViolations.Count == 0,
            "Non-bridge Services types gained unexpected Avalonia references:\n"
            + string.Join("\n", avaloniaViolations.OrderBy(item => item, StringComparer.Ordinal)));

        var staleAllowlistEntries = AllowedAvaloniaServiceBridgeTypes
            .Except(observedBridges, StringComparer.Ordinal)
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            staleAllowlistEntries.Length == 0,
            "AllowedAvaloniaServiceBridgeTypes contains types that no longer reference Avalonia; shrink the allowlist:\n"
            + string.Join("\n", staleAllowlistEntries));

        Assert.True(
            layerViolations.Count == 0,
            "Services types (other than ServiceCollectionExtensions) must never depend on ViewModels, Views, Themes, or Converters:\n"
            + string.Join("\n", layerViolations.OrderBy(item => item, StringComparer.Ordinal)));
    }

    [Fact]
    public void ThemeService_does_not_reference_legacy_migration()
    {
        var report = IlAssemblyDependencyScanner.Scan(typeof(DiagnosticEntry).Assembly.Location);
        var type = Assert.Single(
            report.Types,
            item => string.Equals(item.FullName, "Parergon.App.Services.Appearance.ThemeService",
                StringComparison.Ordinal));
        Assert.DoesNotContain(
            type.InternalReferences,
            target => string.Equals(target.FullTypeName, "Parergon.App.Services.LegacyApplicationDataMigration",
                StringComparison.Ordinal));
    }

    [Fact]
    public void Il_scanner_detects_method_body_only_and_async_closure_avalonia_references()
    {
        var report = IlAssemblyDependencyScanner.Scan(typeof(ArchitectureDependencyGuardTests).Assembly.Location);
        var probeType = Assert.Single(
            report.Types,
            type => string.Equals(type.FullName, typeof(MethodBodyOnlyAvaloniaProbe).FullName,
                StringComparison.Ordinal));

        // 该探针类的公开与私有成员签名均为纯 BCL 类型，普通反射扫描签名无法检出；
        // IL 扫描器必须能穿透私有方法体、泛型方法实例化（MethodSpec）以及 async 状态机捕获到 Avalonia 引用。
        Assert.Contains(
            probeType.ExternalReferences,
            ext => IsUiFrameworkAssembly(ext) && ext.FullTypeName == "Avalonia.Threading.Dispatcher");
        Assert.Contains(
            probeType.ExternalReferences,
            ext => IsUiFrameworkAssembly(ext) && ext.FullTypeName == "Avalonia.Point");
    }

    [Fact]
    public void Updates_assembly_has_zero_references_to_avalonia_or_app()
    {
        var updatesAssembly = typeof(UpdateManager).Assembly;
        var report          = IlAssemblyDependencyScanner.Scan(updatesAssembly.Location);
        Assert.NotEmpty(report.Types);

        var violations = new List<string>();
        foreach (var type in report.Types)
        {
            foreach (var ext in type.ExternalReferences)
            {
                if (IsUiFrameworkAssembly(ext)
                    || string.Equals(ext.AssemblyName, "Parergon", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext.AssemblyName, "Parergon.App", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{type.FullName} -> [{ext.AssemblyName}] {ext.FullTypeName}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Parergon.Updates must stay a pure BCL library with zero Avalonia or Parergon.App dependencies:\n"
            + string.Join("\n", violations.OrderBy(item => item, StringComparer.Ordinal)));

        var referencedAssemblies = updatesAssembly.GetReferencedAssemblies();
        Assert.DoesNotContain(
            referencedAssemblies,
            asm => asm.Name is not null
                   && (asm.Name.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)
                       || asm.Name.StartsWith("Semi.Avalonia", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(asm.Name, "Parergon", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(asm.Name, "Parergon.App", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task DiagnosticEntry_thread_tag_uses_configured_probe_and_falls_back_cleanly()
    {
        await AvaloniaTestRuntime.InitializeAsync();

        // 1. 验证 App.Initialize() 已自动注入 Avalonia UI 线程探针：UI 线程记为 "UI"，后台线程记为 "W#xxxx"。
        string? uiTag = null;
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            var entry = new DiagnosticEntry(
                DiagnosticSeverity.Info,
                DiagnosticCategory.RuntimeLog,
                "Tests.Diagnostics",
                "UI thread probe check.");
            uiTag = entry.ThreadTag;
        });
        Assert.Equal("UI", uiTag);

        var workerTag = await Task.Run(() =>
        {
            var entry = new DiagnosticEntry(
                DiagnosticSeverity.Info,
                DiagnosticCategory.RuntimeLog,
                "Tests.Diagnostics",
                "Worker thread probe check.");
            return entry.ThreadTag;
        });
        Assert.Matches(@"^W#\d{4,}$", workerTag);

        // 2. 验证探针抛异常或未配置时的安全降级，并在 finally 中原子恢复原探针。
        var previous = DiagnosticEntry.ConfigureUiThreadProbe(static () =>
            throw new InvalidOperationException("Simulated uninitialized dispatcher."));
        try
        {
            var fallbackEntry = new DiagnosticEntry(
                DiagnosticSeverity.Warning,
                DiagnosticCategory.OperationWarning,
                "Tests.Diagnostics",
                "Fallback probe check.");
            Assert.Matches(@"^W#\d{4,}$", fallbackEntry.ThreadTag);

            DiagnosticEntry.ConfigureUiThreadProbe(null);
            var unconfiguredEntry = new DiagnosticEntry(
                DiagnosticSeverity.Warning,
                DiagnosticCategory.OperationWarning,
                "Tests.Diagnostics",
                "Null probe check.");
            Assert.Matches(@"^W#\d{4,}$", unconfiguredEntry.ThreadTag);
        }
        finally
        {
            DiagnosticEntry.ConfigureUiThreadProbe(previous);
        }
    }

    private static bool IsUiFrameworkAssembly(ExternalTypeRef reference) =>
        string.Equals(reference.AssemblyName, "Avalonia", StringComparison.OrdinalIgnoreCase)
        || reference.AssemblyName.StartsWith("Avalonia.", StringComparison.OrdinalIgnoreCase)
        || reference.AssemblyName.StartsWith("Semi.Avalonia", StringComparison.OrdinalIgnoreCase)
        || reference.AssemblyName.StartsWith("AvaloniaUI.", StringComparison.OrdinalIgnoreCase);

    private static bool IsInNamespaceTree(string candidate, string rootNamespace) =>
        string.Equals(candidate, rootNamespace, StringComparison.Ordinal)
        || candidate.StartsWith(rootNamespace + ".", StringComparison.Ordinal);

    private static bool IsInAnyNamespaceTree(string candidate, IEnumerable<string> rootNamespaces)
    {
        foreach (var root in rootNamespaces)
        {
            if (IsInNamespaceTree(candidate, root))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record ExternalTypeRef(string AssemblyName, string FullTypeName);

    private sealed record InternalTypeRef(string Namespace, string FullTypeName);

    private sealed record ScannedTypeReport(
        string Namespace,
        string FullName,
        IReadOnlyCollection<ExternalTypeRef> ExternalReferences,
        IReadOnlyCollection<InternalTypeRef> InternalReferences);

    private sealed record AssemblyScanReport(IReadOnlyList<ScannedTypeReport> Types);

    private static class IlAssemblyDependencyScanner
    {
        private static readonly OpCode[] OneByteOpCodes = new OpCode[256];
        private static readonly OpCode[] TwoByteOpCodes = new OpCode[256];

        static IlAssemblyDependencyScanner()
        {
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is not OpCode opCode)
                {
                    continue;
                }

                var value = unchecked((ushort)opCode.Value);
                if (value < 0x100)
                {
                    OneByteOpCodes[value] = opCode;
                }
                else if ((value & 0xFF00) == 0xFE00)
                {
                    TwoByteOpCodes[value & 0xFF] = opCode;
                }
            }
        }

        public static AssemblyScanReport Scan(string assemblyPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);

            using var stream   = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var peReader = new PEReader(stream);
            var       reader   = peReader.GetMetadataReader();

            var buckets = new Dictionary<TypeDefinitionHandle, TypeDependencyCollector>();

            foreach (var typeHandle in reader.TypeDefinitions)
            {
                var rootHandle = GetRootEnclosingType(reader, typeHandle);
                var rootDef    = reader.GetTypeDefinition(rootHandle);
                var rootName   = reader.GetString(rootDef.Name);
                if (string.Equals(rootName, "<Module>", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!buckets.TryGetValue(rootHandle, out var collector))
                {
                    var ns       = reader.GetString(rootDef.Namespace);
                    var fullName = string.IsNullOrEmpty(ns) ? rootName : $"{ns}.{rootName}";
                    collector = new TypeDependencyCollector(reader, rootHandle, ns, fullName);
                    buckets.Add(rootHandle, collector);
                }

                collector.ScanTypeDefinition(peReader, typeHandle);
            }

            var reports = buckets.Values
                .Select(item => item.BuildReport())
                .OrderBy(item => item.FullName, StringComparer.Ordinal)
                .ToArray();
            return new AssemblyScanReport(reports);
        }

        private static TypeDefinitionHandle GetRootEnclosingType(MetadataReader reader, TypeDefinitionHandle handle)
        {
            var current = handle;
            while (true)
            {
                var def       = reader.GetTypeDefinition(current);
                var declaring = def.GetDeclaringType();
                if (declaring.IsNil)
                {
                    return current;
                }

                current = declaring;
            }
        }

        private sealed class TypeDependencyCollector : ISignatureTypeProvider<byte, object?>
        {
            private readonly MetadataReader           _reader;
            private readonly TypeDefinitionHandle     _rootHandle;
            private readonly string                   _namespace;
            private readonly string                   _fullName;
            private readonly HashSet<ExternalTypeRef> _externalRefs = [];
            private readonly HashSet<InternalTypeRef> _internalRefs = [];

            public TypeDependencyCollector(
                MetadataReader reader,
                TypeDefinitionHandle rootHandle,
                string ns,
                string fullName)
            {
                _reader     = reader;
                _rootHandle = rootHandle;
                _namespace  = ns;
                _fullName   = fullName;
            }

            public ScannedTypeReport BuildReport() =>
                new(_namespace, _fullName, _externalRefs, _internalRefs);

            public void ScanTypeDefinition(PEReader peReader, TypeDefinitionHandle typeHandle)
            {
                var typeDef = _reader.GetTypeDefinition(typeHandle);
                InspectEntityHandle(typeDef.BaseType);
                InspectCustomAttributes(typeDef.GetCustomAttributes());

                foreach (var ifaceHandle in typeDef.GetInterfaceImplementations())
                {
                    var iface = _reader.GetInterfaceImplementation(ifaceHandle);
                    InspectEntityHandle(iface.Interface);
                    InspectCustomAttributes(iface.GetCustomAttributes());
                }

                InspectGenericParameters(typeDef.GetGenericParameters());

                foreach (var fieldHandle in typeDef.GetFields())
                {
                    var field = _reader.GetFieldDefinition(fieldHandle);
                    field.DecodeSignature(this, genericContext: null);
                    InspectCustomAttributes(field.GetCustomAttributes());
                }

                foreach (var propHandle in typeDef.GetProperties())
                {
                    var prop = _reader.GetPropertyDefinition(propHandle);
                    prop.DecodeSignature(this, genericContext: null);
                    InspectCustomAttributes(prop.GetCustomAttributes());
                }

                foreach (var eventHandle in typeDef.GetEvents())
                {
                    var evt = _reader.GetEventDefinition(eventHandle);
                    InspectEntityHandle(evt.Type);
                    InspectCustomAttributes(evt.GetCustomAttributes());
                }

                foreach (var methodHandle in typeDef.GetMethods())
                {
                    ScanMethodDefinition(peReader, methodHandle);
                }
            }

            private void ScanMethodDefinition(PEReader peReader, MethodDefinitionHandle methodHandle)
            {
                var method = _reader.GetMethodDefinition(methodHandle);
                method.DecodeSignature(this, genericContext: null);
                InspectGenericParameters(method.GetGenericParameters());
                InspectCustomAttributes(method.GetCustomAttributes());

                foreach (var paramHandle in method.GetParameters())
                {
                    var parameter = _reader.GetParameter(paramHandle);
                    InspectCustomAttributes(parameter.GetCustomAttributes());
                }

                if (method.RelativeVirtualAddress == 0)
                {
                    return;
                }

                var body = peReader.GetMethodBody(method.RelativeVirtualAddress);
                if (!body.LocalSignature.IsNil)
                {
                    var localSig = _reader.GetStandaloneSignature(body.LocalSignature);
                    localSig.DecodeLocalSignature(this, genericContext: null);
                }

                foreach (var region in body.ExceptionRegions)
                {
                    if (!region.CatchType.IsNil)
                    {
                        InspectEntityHandle(region.CatchType);
                    }
                }

                var ilBytes = body.GetILBytes();
                if (ilBytes is not null)
                {
                    ScanIlBytes(ilBytes);
                }
            }

            private void ScanIlBytes(byte[] il)
            {
                var offset = 0;
                while (offset < il.Length)
                {
                    var    first = il[offset++];
                    OpCode opCode;
                    if (first == 0xFE)
                    {
                        if (offset >= il.Length)
                        {
                            break;
                        }

                        opCode = TwoByteOpCodes[il[offset++]];
                    }
                    else
                    {
                        opCode = OneByteOpCodes[first];
                    }

                    switch (opCode.OperandType)
                    {
                        case OperandType.InlineNone:
                            break;

                        case OperandType.ShortInlineBrTarget:
                        case OperandType.ShortInlineI:
                        case OperandType.ShortInlineVar:
                            offset += 1;
                            break;

                        case OperandType.InlineVar:
                            offset += 2;
                            break;

                        case OperandType.InlineBrTarget:
                        case OperandType.InlineI:
                        case OperandType.InlineString:
                        case OperandType.ShortInlineR:
                            offset += 4;
                            break;

                        case OperandType.InlineI8:
                        case OperandType.InlineR:
                            offset += 8;
                            break;

                        case OperandType.InlineSwitch:
                            var count = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
                            offset += 4 + (count * 4);
                            break;

                        case OperandType.InlineField:
                        case OperandType.InlineMethod:
                        case OperandType.InlineSig:
                        case OperandType.InlineTok:
                        case OperandType.InlineType:
                            var rawToken = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
                            offset += 4;
                            InspectEntityHandle(MetadataTokens.EntityHandle(rawToken));
                            break;
                    }
                }
            }

            private void InspectGenericParameters(GenericParameterHandleCollection parameters)
            {
                foreach (var gpHandle in parameters)
                {
                    var gp = _reader.GetGenericParameter(gpHandle);
                    InspectCustomAttributes(gp.GetCustomAttributes());
                    foreach (var constraintHandle in gp.GetConstraints())
                    {
                        var constraint = _reader.GetGenericParameterConstraint(constraintHandle);
                        InspectEntityHandle(constraint.Type);
                        InspectCustomAttributes(constraint.GetCustomAttributes());
                    }
                }
            }

            private void InspectCustomAttributes(CustomAttributeHandleCollection attributes)
            {
                foreach (var attrHandle in attributes)
                {
                    var attr = _reader.GetCustomAttribute(attrHandle);
                    InspectEntityHandle(attr.Constructor);
                }
            }

            private void InspectEntityHandle(EntityHandle handle)
            {
                if (handle.IsNil)
                {
                    return;
                }

                switch (handle.Kind)
                {
                    case HandleKind.TypeReference:
                        RecordTypeReference((TypeReferenceHandle)handle);
                        break;

                    case HandleKind.TypeDefinition:
                        RecordTypeDefinition((TypeDefinitionHandle)handle);
                        break;

                    case HandleKind.TypeSpecification:
                        _reader.GetTypeSpecification((TypeSpecificationHandle)handle)
                            .DecodeSignature(this, genericContext: null);
                        break;

                    case HandleKind.MemberReference:
                        var memberRef = _reader.GetMemberReference((MemberReferenceHandle)handle);
                        InspectEntityHandle(memberRef.Parent);
                        if (memberRef.GetKind() == MemberReferenceKind.Method)
                        {
                            memberRef.DecodeMethodSignature(this, genericContext: null);
                        }
                        else
                        {
                            memberRef.DecodeFieldSignature(this, genericContext: null);
                        }

                        break;

                    case HandleKind.MethodDefinition:
                        var methodDef = _reader.GetMethodDefinition((MethodDefinitionHandle)handle);
                        RecordTypeDefinition(methodDef.GetDeclaringType());
                        break;

                    case HandleKind.FieldDefinition:
                        var fieldDef = _reader.GetFieldDefinition((FieldDefinitionHandle)handle);
                        RecordTypeDefinition(fieldDef.GetDeclaringType());
                        break;

                    case HandleKind.MethodSpecification:
                        var methodSpec = _reader.GetMethodSpecification((MethodSpecificationHandle)handle);
                        InspectEntityHandle(methodSpec.Method);
                        methodSpec.DecodeSignature(this, genericContext: null);
                        break;

                    case HandleKind.StandaloneSignature:
                        var standalone = _reader.GetStandaloneSignature((StandaloneSignatureHandle)handle);
                        if (standalone.GetKind() == StandaloneSignatureKind.Method)
                        {
                            standalone.DecodeMethodSignature(this, genericContext: null);
                        }
                        else
                        {
                            standalone.DecodeLocalSignature(this, genericContext: null);
                        }

                        break;
                }
            }

            private void RecordTypeReference(TypeReferenceHandle handle)
            {
                var segments = new List<string>();
                var current  = handle;

                while (true)
                {
                    var typeRef = _reader.GetTypeReference(current);
                    var name    = _reader.GetString(typeRef.Name);
                    var ns      = _reader.GetString(typeRef.Namespace);
                    segments.Add(string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}");

                    var scope = typeRef.ResolutionScope;
                    if (scope.IsNil)
                    {
                        _externalRefs.Add(new ExternalTypeRef("<unknown>", ComposeNestedName(segments)));
                        return;
                    }

                    if (scope.Kind == HandleKind.TypeReference)
                    {
                        current = (TypeReferenceHandle)scope;
                        continue;
                    }

                    if (scope.Kind == HandleKind.AssemblyReference)
                    {
                        var asmRef  = _reader.GetAssemblyReference((AssemblyReferenceHandle)scope);
                        var asmName = _reader.GetString(asmRef.Name);
                        _externalRefs.Add(new ExternalTypeRef(asmName, ComposeNestedName(segments)));
                    }

                    return;
                }
            }

            private static string ComposeNestedName(List<string> innermostFirst)
            {
                if (innermostFirst.Count == 1)
                {
                    return innermostFirst[0];
                }

                innermostFirst.Reverse();
                return string.Join("+", innermostFirst);
            }

            private void RecordTypeDefinition(TypeDefinitionHandle handle)
            {
                if (handle.IsNil)
                {
                    return;
                }

                var targetRoot = GetRootEnclosingType(_reader, handle);
                if (targetRoot == _rootHandle)
                {
                    return;
                }

                var def      = _reader.GetTypeDefinition(targetRoot);
                var name     = _reader.GetString(def.Name);
                var ns       = _reader.GetString(def.Namespace);
                var fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
                _internalRefs.Add(new InternalTypeRef(ns, fullName));
            }

            public byte GetPrimitiveType(PrimitiveTypeCode typeCode) => 0;

            public byte GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
            {
                RecordTypeDefinition(handle);
                return 0;
            }

            public byte GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
            {
                RecordTypeReference(handle);
                return 0;
            }

            public byte GetSZArrayType(byte elementType) => 0;

            public byte GetArrayType(byte elementType, ArrayShape shape) => 0;

            public byte GetByReferenceType(byte elementType) => 0;

            public byte GetPointerType(byte elementType) => 0;

            public byte GetGenericInstantiation(byte genericType, ImmutableArray<byte> typeArguments) => 0;

            public byte GetGenericMethodParameter(object? genericContext, int index) => 0;

            public byte GetGenericTypeParameter(object? genericContext, int index) => 0;

            public byte GetFunctionPointerType(MethodSignature<byte> signature) => 0;

            public byte GetModifiedType(byte modifier, byte unmodifiedType, bool isRequired) => 0;

            public byte GetPinnedType(byte elementType) => 0;

            public byte GetTypeFromSpecification(
                MetadataReader reader,
                object? genericContext,
                TypeSpecificationHandle handle,
                byte rawTypeKind)
            {
                reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
                return 0;
            }
        }
    }
}

/// <summary>
/// 专用于验证 IL 扫描器穿透能力的测试探针：所有公开与私有成员签名均无 Avalonia 类型，
/// 仅在私有方法体、泛型方法实例化（MethodSpec）与 async 状态机内部访问 Avalonia。
/// </summary>
file sealed class MethodBodyOnlyAvaloniaProbe
{
    public static async Task<int> ExecuteHiddenProbeAsync()
    {
        await Task.Yield();
        var emptyPoints = Array.Empty<Point>();
        return CheckOnCurrentThread() ? emptyPoints.Length : -1;
    }

    private static bool CheckOnCurrentThread()
    {
        try
        {
            return Dispatcher.UIThread.CheckAccess();
        }
        catch
        {
            return false;
        }
    }
}
