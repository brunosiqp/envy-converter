using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;
namespace EnvyConverter.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        EnvyConverter.Conversion.ImageConverter.Codec = new Services.AndroidImageCodec();
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        return builder.Build();
    }
}
