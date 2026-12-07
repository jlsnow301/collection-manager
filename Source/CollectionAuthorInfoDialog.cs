using System;
using Brutal.TextureApi.Stb;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionAuthorInfoDialog : Window
{
    private readonly string source;
    private readonly AuthorCollection info;
    private Texture2D banner;
    private Vector2 scroll;

    internal CollectionAuthorInfoDialog(string source, AuthorCollection info)
    {
        this.source = source;
        this.info = info;
        doCloseX = true;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
    }

    public override Vector2 InitialSize => new(Math.Min(580, UI.screenWidth - 24), Math.Min(460, UI.screenHeight - 24));

    public override void PostOpen()
    {
        base.PostOpen();
        if (info.BannerPath == null || ModCollectionManifest.ReadBanner(info.BannerPath) is not { } bytes)
            return;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (ImageConversion.LoadImage(texture, bytes, markNonReadable: true))
                banner = texture;
        }
        catch (StbTextureReadException)
        {
        }
        finally
        {
            if (banner == null)
                UnityEngine.Object.Destroy(texture);
        }
    }

    public override void PostClose()
    {
        if (banner != null)
        {
            UnityEngine.Object.Destroy(banner);
            banner = null;
        }
        base.PostClose();
    }

    public override void DoWindowContents(Rect rect)
    {
        var previousFont = Text.Font;
        Text.Font = GameFont.Medium;
        var title = new Rect(0, 0, rect.width - 30, 34);
        const string heading = "Collection info";
        Widgets.Label(title, heading);
        Text.Font = GameFont.Small;
        var attribution = $"Info provided by {source}";
        var attributionRect = new Rect(0, 38, rect.width, 24);
        Widgets.Label(attributionRect, attribution.Truncate(attributionRect.width));
        TooltipHandler.TipRegion(attributionRect, attribution);

        var viewport = new Rect(0, 70, rect.width, Math.Max(0, rect.height - 70));
        var width = viewport.width - 16;
        var bannerHeight = banner == null ? 0 : Math.Min(180, width * banner.height / banner.width);
        var descriptionHeight = info.Description == null ? 0 : Text.CalcHeight(info.Description, width);
        var height = (bannerHeight > 0 ? bannerHeight + 8 : 0) +
            (descriptionHeight > 0 ? descriptionHeight + 8 : 0) + info.Links.Length * 34;
        Widgets.BeginScrollView(viewport, ref scroll, new Rect(0, 0, width, height));
        var y = 0f;
        if (banner != null)
        {
            GUI.DrawTexture(new Rect(0, y, width, bannerHeight), banner, ScaleMode.ScaleToFit);
            y += bannerHeight + 8;
        }
        if (info.Description != null)
        {
            Widgets.Label(new Rect(0, y, width, descriptionHeight), info.Description);
            y += descriptionHeight + 8;
        }
        foreach (var link in info.Links)
        {
            var url = link.Url.AbsoluteUri;
            var label = $"{link.Label} · {link.Url.IdnHost}";
            var button = new Rect(0, y, width, 29);
            TooltipHandler.TipRegion(button, url);
            if (Widgets.ButtonText(button, label.Truncate(width - 12)))
                Application.OpenURL(url);
            y += 34;
        }
        Widgets.EndScrollView();
        Text.Font = previousFont;
    }
}
