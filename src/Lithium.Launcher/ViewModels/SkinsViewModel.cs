using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lithium.Launcher.Controls;

namespace Lithium.Launcher.ViewModels;

/// <summary>Скин в списке библиотеки.</summary>
public partial class SkinCardVm : ObservableObject
{
    public SkinEntry Entry { get; }
    public Bitmap? Thumb { get; }
    readonly Action<SkinCardVm> _changed;

    [ObservableProperty] private string name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Detail))] private bool slim;
    [ObservableProperty] private bool isWorn;

    public string Detail => Slim ? "Тонкие руки · Alex" : "Обычные руки · Steve";

    public SkinCardVm(SkinEntry entry, Bitmap? thumb, Action<SkinCardVm> changed)
    {
        Entry = entry; Thumb = thumb; _changed = changed;
        name = entry.Name;
        slim = entry.Variant == SkinVariant.Slim;
    }

    partial void OnNameChanged(string value) { Entry.Name = value; _changed(this); }
    partial void OnSlimChanged(bool value) { Entry.Variant = value ? SkinVariant.Slim : SkinVariant.Classic; _changed(this); }
}

/// <summary>Плащ в списке библиотеки.</summary>
public partial class CapeCardVm : ObservableObject
{
    public CapeEntry Entry { get; }
    public Bitmap? Thumb { get; }
    public string Detail { get; }
    readonly Action<CapeCardVm> _changed;

    [ObservableProperty] private string name;
    [ObservableProperty] private bool isWorn;

    public CapeCardVm(CapeEntry entry, Bitmap? thumb, string detail, Action<CapeCardVm> changed)
    {
        Entry = entry; Thumb = thumb; Detail = detail; _changed = changed;
        name = entry.Name;
    }

    partial void OnNameChanged(string value) { Entry.Name = value; _changed(this); }
}

/// <summary>Раздел «Скины»: библиотека PNG-текстур скинов и плащей, 3D-превью, выбор скина и плаща для профиля.</summary>
public partial class SkinsViewModel : ObservableObject
{
    readonly MainViewModel _m;
    readonly Func<Task<string?>> _pickFile, _pickCapeFile;
    readonly Dictionary<string, RawImage> _images = new();
    readonly Dictionary<string, RawImage> _capeImages = new();
    SkinService Svc => _m.Ctx.Skins;

    public ObservableCollection<SkinCardVm> Items { get; } = new();
    public ObservableCollection<CapeCardVm> Capes { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection)), NotifyPropertyChangedFor(nameof(CanWear))]
    private SkinCardVm? selected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCapeSelection)), NotifyPropertyChangedFor(nameof(CanWearCape))]
    private CapeCardVm? selectedCape;
    [ObservableProperty] private bool showCape = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PreviewEmpty))] private SkinTexture? preview;
    [ObservableProperty] private string targetText = "";
    [ObservableProperty] private string serverInput = "";

    public bool HasSelection => Selected != null;
    public bool IsEmpty => Items.Count == 0;
    public bool CanWear => Selected != null && _m.SelectedAccount is { IsOffline: true };
    public bool HasCapeSelection => SelectedCape != null;
    public bool CapesEmpty => Capes.Count == 0;
    public bool CanWearCape => SelectedCape != null && _m.SelectedAccount is { IsOffline: true };
    /// <summary>Модель показывать нечем: нет ни выбранного скина, ни выбранного плаща.</summary>
    public bool PreviewEmpty => Preview == null;

    public SkinsViewModel(MainViewModel main, Func<Task<string?>> pickFile, Func<Task<string?>> pickCapeFile)
    {
        _m = main;
        _pickFile = pickFile;
        _pickCapeFile = pickCapeFile;
        foreach (var e in Svc.Lib.Skins) Items.Add(MakeCard(e));
        foreach (var e in Svc.Lib.Capes) Capes.Add(MakeCapeCard(e));
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
        Capes.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CapesEmpty));
        ServerInput = _m.Ctx.Settings.SkinServerUrl;
        Selected = Items.FirstOrDefault();
    }

    SkinCardVm MakeCard(SkinEntry e)
    {
        Bitmap? thumb = null;
        try
        {
            var img = Svc.LoadForRender(e);
            _images[e.Id] = img;
            thumb = BitmapUtil.FromBgra(SkinImage.RenderFace(img, 4), 32, 32);
        }
        catch (Exception ex) { Log.Warn($"Не удалось прочитать скин «{e.Name}»: {ex.Message}"); }
        return new SkinCardVm(e, thumb, OnCardChanged);
    }

    CapeCardVm MakeCapeCard(CapeEntry e)
    {
        Bitmap? thumb = null;
        var detail = "";
        try
        {
            var img = Svc.LoadCapeForRender(e);
            _capeImages[e.Id] = img;
            thumb = BitmapUtil.FromBgra(CapeImage.RenderFront(img, 3), 30, 48);
            detail = $"{img.Width}×{img.Height}";
        }
        catch (Exception ex) { Log.Warn($"Не удалось прочитать плащ «{e.Name}»: {ex.Message}"); }
        return new CapeCardVm(e, thumb, detail, OnCapeChanged);
    }

    void OnCapeChanged(CapeCardVm card)
    {
        try { Svc.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить плащи: " + e.Message); }
    }

    void OnCardChanged(SkinCardVm card)
    {
        try { Svc.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить скины: " + e.Message); }
        if (card == Selected && Preview?.Slim != card.Slim) RebuildPreview();
    }

    partial void OnSelectedChanged(SkinCardVm? value) => RebuildPreview();
    partial void OnSelectedCapeChanged(CapeCardVm? value) => RebuildPreview();
    partial void OnShowCapeChanged(bool value) => RebuildPreview();

    /// <summary>Модель: выбранный скин (или стандартный, если выбран только плащ) и выбранный плащ, если его не скрыли.</summary>
    void RebuildPreview()
    {
        SkinTexture? tex = null;
        if (Selected is { } s && _images.TryGetValue(s.Entry.Id, out var img)) tex = new SkinTexture(img, s.Slim);
        RawImage? cape = null;
        if (ShowCape && SelectedCape is { } c && _capeImages.TryGetValue(c.Entry.Id, out var ci)) cape = ci;
        if (tex == null && cape != null) tex = DefaultSkin.Texture;
        Preview = tex == null ? null : cape == null ? tex : tex with { Cape = cape };
    }

    /// <summary>Вызывается при смене выбранного профиля: обновляет значок «Надет» и подсказку.</summary>
    public void RefreshWorn()
    {
        var acc = _m.SelectedAccount;
        var wornId = acc != null ? Svc.Worn(acc.Id)?.Id : null;
        foreach (var c in Items) c.IsWorn = c.Entry.Id == wornId;
        var wornCapeId = acc != null ? Svc.WornCape(acc.Id)?.Id : null;
        foreach (var c in Capes) c.IsWorn = c.Entry.Id == wornCapeId;
        if (SelectedCape == null && wornCapeId != null) SelectedCape = Capes.FirstOrDefault(c => c.Entry.Id == wornCapeId);   // на модели видно то, что надето
        TargetText = acc == null ? "Сначала создайте профиль на вкладке «Аккаунты»."
            : acc.IsOffline ? $"Профиль: {acc.Name} (офлайн). Скин и плащ применятся при следующем запуске игры."
            : $"Профиль {acc.Name} — Microsoft: подмена скина и плаща работает только на офлайн-профилях.";
        OnPropertyChanged(nameof(CanWear));
        OnPropertyChanged(nameof(CanWearCape));
        _m.RefreshHeroSkin();   // персонаж на главном экране должен сразу показать новый скин
    }

    [RelayCommand]
    private async Task Import()
    {
        var path = await _pickFile();
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var e = Svc.Import(path);
            var card = MakeCard(e);
            Items.Add(card);
            Selected = card;
            RefreshWorn();
            _m.AchAdd("skinsImported");
            _m.Status = $"Скин «{e.Name}» добавлен — нажмите «Носить», чтобы надеть его на профиль";
        }
        catch (SkinException ex) { _m.Status = ex.Message; }
        catch (Exception ex) { Log.Error("Добавление скина", ex); _m.Status = "Не удалось добавить скин: " + ex.Message; }
    }

    [RelayCommand]
    private void Wear()
    {
        if (Selected is not { } s) return;
        if (_m.SelectedAccount is not { } acc) { _m.Status = "Сначала создайте профиль на вкладке «Аккаунты»"; return; }
        if (!acc.IsOffline) { _m.Status = "Скины Lithium работают только с офлайн-профилем"; return; }
        Svc.Wear(acc.Id, s.Entry);
        RefreshWorn();
        _m.AchMark("skinsWorn");
        _m.Status = $"Скин «{s.Name}» надет на профиль {acc.Name} — запустите игру";
    }

    [RelayCommand]
    private void Unwear()
    {
        if (_m.SelectedAccount is not { } acc) return;
        Svc.Wear(acc.Id, null);
        RefreshWorn();
        _m.Status = $"Профиль {acc.Name} снова со стандартным скином";
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is not { } s) return;
        int i = Items.IndexOf(s);
        Svc.Delete(s.Entry);
        _images.Remove(s.Entry.Id);
        Items.Remove(s);
        Selected = Items.Count == 0 ? null : Items[Math.Min(i, Items.Count - 1)];
        RefreshWorn();
        _m.Status = $"Скин «{s.Name}» удалён";
    }

    [RelayCommand]
    private async Task ImportCape()
    {
        var path = await _pickCapeFile();
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var e = Svc.ImportCape(path);
            var card = MakeCapeCard(e);
            Capes.Add(card);
            SelectedCape = card;
            RefreshWorn();
            _m.Status = $"Плащ «{e.Name}» добавлен — нажмите «Носить», чтобы надеть его на профиль";
        }
        catch (SkinException ex) { _m.Status = ex.Message; }
        catch (Exception ex) { Log.Error("Добавление плаща", ex); _m.Status = "Не удалось добавить плащ: " + ex.Message; }
    }

    [RelayCommand]
    private void WearCape()
    {
        if (SelectedCape is not { } c) return;
        if (_m.SelectedAccount is not { } acc) { _m.Status = "Сначала создайте профиль на вкладке «Аккаунты»"; return; }
        if (!acc.IsOffline) { _m.Status = "Плащи Lithium работают только с офлайн-профилем"; return; }
        Svc.WearCape(acc.Id, c.Entry);
        RefreshWorn();
        _m.Status = $"Плащ «{c.Name}» надет на профиль {acc.Name} — запустите игру";
    }

    [RelayCommand]
    private void UnwearCape()
    {
        if (_m.SelectedAccount is not { } acc) return;
        Svc.WearCape(acc.Id, null);
        RefreshWorn();
        _m.Status = $"Профиль {acc.Name} снова без плаща";
    }

    [RelayCommand]
    private void DeleteCape()
    {
        if (SelectedCape is not { } c) return;
        int i = Capes.IndexOf(c);
        Svc.DeleteCape(c.Entry);
        _capeImages.Remove(c.Entry.Id);
        Capes.Remove(c);
        SelectedCape = Capes.Count == 0 ? null : Capes[Math.Min(i, Capes.Count - 1)];
        RefreshWorn();
        _m.Status = $"Плащ «{c.Name}» удалён";
    }

    [RelayCommand]
    private void ApplyServer()
    {
        var raw = ServerInput.Trim();
        var url = SkinService.NormalizeUrl(raw);
        if (raw != "" && url == null) { _m.Status = "Адрес должен начинаться с http:// или https://"; return; }
        _m.Ctx.Settings.SkinServerUrl = url ?? "";
        try { _m.Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить настройки: " + e.Message); }
        ServerInput = url ?? "";
        _m.Status = url == null ? "Общий сервер отключён — скин и плащ видны только вам" : "Общий сервер скинов сохранён";
    }
}
