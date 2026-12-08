using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private long                     _fontHintGeneration;
    private CancellationTokenSource? _fontHintCancellation;
    private string                   _fontFallbackHints = "";
    public  string                   FontFallbackHints    => _fontFallbackHints;
    public  bool                     HasFontFallbackHints => FontFallbackHints.Length != 0;

    private void ClearFontFallbackHints()
    {
        _fontHintGeneration = checked(_fontHintGeneration + 1);
        _fontHintCancellation?.Cancel();
        _fontHintCancellation = null;
        SetFontFallbackHints("");
    }

    private async Task RefreshFontFallbackHintsAsync(ContainerNativePlan plan)
    {
        ClearFontFallbackHints();
        if (_fieldFonts is null || _fieldFontHints is null || IsDisposed)
        {
            return;
        }

        var       generation   = _fontHintGeneration;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _fontHintCancellation = cancellation;
        try
        {
            var messages = new List<string>();
            foreach (var item in plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                         .OfType<NativeTextInfoBarItem>())
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var font = _fieldFonts.Resources.FirstOrDefault(resource =>
                    string.Equals(resource.AbsolutePath, item.FontPath,
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                    && resource.FreeTypeFaceIndex == item.FontFaceIndex);
                if (font is null)
                {
                    continue;
                }

                var message = await _fieldFontHints.GetResolvedHintAsync(new FontFallbackHintRequest(font,
                    item.FontSizePx,
                    item.FontFallbacks, item.Text, item.SyntheticItalic, item.SyntheticBold), cancellation.Token);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    messages.Add(message);
                }
            }

            if (!IsDisposed && generation == _fontHintGeneration && !cancellation.IsCancellationRequested)
            {
                SetFontFallbackHints(string.Join(Environment.NewLine, messages.Distinct(StringComparer.Ordinal)));
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!IsDisposed && generation == _fontHintGeneration)
            {
                SetFontFallbackHints(exception.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_fontHintCancellation, cancellation))
            {
                _fontHintCancellation = null;
            }
        }
    }

    private void SetFontFallbackHints(string value)
    {
        SetProperty(ref _fontFallbackHints, value, nameof(FontFallbackHints));
        OnPropertyChanged(nameof(HasFontFallbackHints));
    }
}
