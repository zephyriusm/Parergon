using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;

namespace Parergon.App;

internal static class Program
{
    // 将完整的无衬线复合链设为默认字族，而不通过全局 FontFallbacks 覆盖中文：
    // 在 Avalonia 12.1 中，FontManagerOptions.FontFallbacks 优先级高于复合 FontFamily 的后续段，
    // 若在全局 FontFallbacks 中配置 Noto Sans SC，会截胡 Font.DisplaySerif 中的 Noto Serif SC。
    private const string UiFontFamilyName =
        "avares://Parergon/Assets/Fonts/Inter#Inter, avares://Parergon/Assets/Fonts/NotoSansSC#Noto Sans SC, Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC, Source Han Sans SC, sans-serif";

    private static FontManagerOptions CreateFontManagerOptions()
    {
        return new FontManagerOptions
        {
            DefaultFamilyName = UiFontFamilyName,
        };
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (TemplatePreviewGenerationCommandOptions.IsCommand(args))
        {
            return RunTemplatePreviewGenerationCommand(args);
        }

        if (RenderCommandOptions.IsRenderCommand(args))
        {
            return RunRenderCommand(args);
        }

        if (NativeReviewRequestCommandOptions.IsCommand(args))
        {
            return RunNativeReviewRequestCommand(args);
        }

        try
        {
            _ = DeveloperModeCommandLineOptions.TryExtract(args, out _);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"Startup argument error: {exception.Message}");
            return 2;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>();
#if PARERGON_PLATFORM_WIN32
        builder = builder.UseWin32();
#elif PARERGON_PLATFORM_MACOS
        builder = builder.UseAvaloniaNative();
#elif PARERGON_PLATFORM_LINUX
        builder = builder.UseX11();
#else
#error Unsupported Parergon desktop target platform.
#endif
        return builder
            .UseSkia()
            .UseHarfBuzz()
            .With(CreateFontManagerOptions())
            .LogToTrace();
    }

    private static void InitializeCommandRendering()
    {
        // Command rendering uses real Skia codecs without creating a desktop window.
        // TemplatePreviewGenerationService 的预览位图编码，以及三条 CLI 命令在 autoContrast 模板下
        // 触发的 TemplateAutomaticForegroundResolver（WriteableBitmap 8x8 对比度采样）均依赖 Avalonia Headless Skia。
        AppBuilder.Configure<Application>()
            .With(CreateFontManagerOptions())
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .LogToTrace()
            .SetupWithoutStarting();
    }

    private static int RunTemplatePreviewGenerationCommand(string[] args)
    {
        try
        {
            var command = TemplatePreviewGenerationCommandOptions.Parse(args);
            InitializeCommandRendering();
            var registrations = new ServiceCollection().AddWatermarkCoreServices();
            registrations.AddSingleton(ApplicationConfigurationService.CreateBuiltInDefaultsOnly());

            using var services  = registrations.BuildServiceProvider();
            var       result    = services.GetRequiredService<TemplatePreviewGenerationService>().Generate(command);
            var       generated = result.Previews.Count(preview => !preview.Reused);
            var       reused    = result.Previews.Count - generated;
            Console.WriteLine(
                $"Checked {result.Previews.Count} template previews ({generated} generated, {reused} reused) in '{result.TemplatesDirectory}'.");

            return 0;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"Template preview command error: {exception.Message}");
            Console.Error.WriteLine(TemplatePreviewGenerationCommandOptions.Usage);
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Template preview generation failed: {exception.Message}");
            return 1;
        }
    }

    private static int RunRenderCommand(string[] args)
    {
        try
        {
            var request = RenderCommandOptions.Parse(args);

            InitializeCommandRendering();

            using var serviceProvider = new ServiceCollection()
                .AddWatermarkCoreServices()
                .BuildServiceProvider();

            var renderPipeline = serviceProvider.GetRequiredService<MinimalImageRenderPipeline>();
            var result         = renderPipeline.Render(request);

            Console.WriteLine(
                $"Rendered '{result.InputPath}' with '{result.TemplatePath}' to '{result.OutputPath}' ({result.OutputImageSize.Width} × {result.OutputImageSize.Height} px).");
            return 0;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"Render command error: {exception.Message}");
            Console.Error.WriteLine(RenderCommandOptions.Usage);
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Render failed: {exception.Message}");
            return 1;
        }
    }

    private static int RunNativeReviewRequestCommand(string[] args)
    {
        try
        {
            var command = NativeReviewRequestCommandOptions.Parse(args);
            InitializeCommandRendering();
            using var serviceProvider = new ServiceCollection()
                .AddWatermarkCoreServices()
                .BuildServiceProvider();
            var generator = serviceProvider.GetRequiredService<NativeReviewRequestService>();
            var result    = generator.Generate(command);

            Console.WriteLine(
                $"Generated Native review request '{result.RequestPath}' for '{result.InputPath}'.");
            Console.WriteLine($"Native output path: '{result.OutputPath}'.");
            foreach (var warning in result.MetadataWarnings.Concat(result.FontWarnings))
            {
                Console.Error.WriteLine($"Review request warning: {warning}");
            }

            return 0;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"Native review request error: {exception.Message}");
            Console.Error.WriteLine(NativeReviewRequestCommandOptions.Usage);
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Native review request failed: {exception.Message}");
            return 1;
        }
    }
}
