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

/// <summary>Раздел «Скины»: библиотека PNG-текстур, 3D-превью, выбор скина для профиля.</summary>
public partial class SkinsViewModel : ObservableObject
{
    readonly MainViewModel _m;
    readonly Func<Task<string?>> _pickFile;
    readonly Dictionary<string, RawImage> _images = new();
    SkinService Svc => _m.Ctx.Skins;

    public ObservableCollection<SkinCardVm> Items { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection)), NotifyPropertyChangedFor(nameof(CanWear))]
    private SkinCardVm? selected;
    [ObservableProperty] private SkinTexture? preview;
    [ObservableProperty] private string targetText = "";
    [ObservableProperty] private string serverInput = "";

    public bool HasSelection => Selected != null;
    public bool IsEmpty => Items.Count == 0;
    public bool CanWear => Selected != null && _m.SelectedAccount is { IsOffline: true };

    public SkinsViewModel(MainViewModel main, Func<Task<string?>> pickFile)
    {
        _m = main;
        _pickFile = pickFile;
        foreach (var e in Svc.Lib.Skins) Items.Add(MakeCard(e));
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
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

    void OnCardChanged(SkinCardVm card)
    {
        try { Svc.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить скины: " + e.Message); }
        if (card == Selected && Preview?.Slim != card.Slim) RebuildPreview();
    }

    partial void OnSelectedChanged(SkinCardVm? value) => RebuildPreview();

    void RebuildPreview()
    {
        if (Selected is not { } s || !_images.TryGetValue(s.Entry.Id, out var img)) { Preview = null; return; }
        Preview = new SkinTexture(img, s.Slim);
    }

    /// <summary>Вызывается при смене выбранного профиля: обновляет значок «Надет» и подсказку.</summary>
    public void RefreshWorn()
    {
        var acc = _m.SelectedAccount;
        var wornId = acc != null ? Svc.Worn(acc.Id)?.Id : null;
        foreach (var c in Items) c.IsWorn = c.Entry.Id == wornId;
        TargetText = acc == null ? "Сначала создайте профиль на вкладке «Аккаунты»."
            : acc.IsOffline ? $"Профиль: {acc.Name} (офлайн). Скин применится при следующем запуске игры."
            : $"Профиль {acc.Name} — Microsoft: подмена скина работает только на офлайн-профилях.";
        OnPropertyChanged(nameof(CanWear));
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
<<<<<<< HEAD
            _m.AchAdd("skinsImported");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
<<<<<<< HEAD
        _m.AchMark("skinsWorn");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
    private void ApplyServer()
    {
        var raw = ServerInput.Trim();
        var url = SkinService.NormalizeUrl(raw);
        if (raw != "" && url == null) { _m.Status = "Адрес должен начинаться с http:// или https://"; return; }
        _m.Ctx.Settings.SkinServerUrl = url ?? "";
        try { _m.Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить настройки: " + e.Message); }
        ServerInput = url ?? "";
        _m.Status = url == null ? "Общий сервер отключён — скин виден только вам" : "Общий сервер скинов сохранён";
    }
}
