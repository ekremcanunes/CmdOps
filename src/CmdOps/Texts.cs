using System;
using System.Globalization;

namespace CmdOps;

public enum Language { English, Turkish }

/// <summary>The language the app speaks right now.</summary>
public static class Lang
{
    public static Language Current { get; private set; } = Language.English;

    /// <summary>Every text the app shows, in the current language.</summary>
    public static Texts T { get; private set; } = Texts.For(Language.English);

    public static void Set(Language language)
    {
        Current = language;
        T = Texts.For(language);
    }

    /// <summary>The language Windows itself is shown in: the default until one is picked in the app.</summary>
    public static Language FromWindows()
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? Language.Turkish : Language.English;

    /// <summary>The short code kept in state.ini.</summary>
    public static string Code(Language language) => language == Language.Turkish ? "tr" : "en";

    /// <summary>The language's own name, for the menu.</summary>
    public static string NameOf(Language language) => language == Language.Turkish ? "Türkçe" : "English";

    public static bool TryParse(string? text, out Language language)
    {
        // Ordinal after folding: under Turkish culture "TURKISH".ToLower() is "turkısh".
        switch ((text ?? "").Trim().Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i').ToLowerInvariant())
        {
            case "tr": case "turkish": case "türkçe": case "turkce":
                language = Language.Turkish;
                return true;
            case "en": case "english": case "ingilizce":
                language = Language.English;
                return true;
            default:
                language = Language.English;
                return false;
        }
    }
}

/// <summary>
/// Every text the app shows. The values written here are the English ones; <see cref="For"/> returns a
/// copy with the Turkish ones. A test checks that no text is left untranslated and that the {0}
/// placeholders agree.
/// </summary>
public sealed class Texts
{
    static readonly Texts English = new();

    static readonly Texts Turkish = new()
    {
        // ----- Panel -----
        DragToMove = "Taşımak için sürükleyin",
        TypingClickToStop = "Yazılıyor… durdurmak için tıklayın",
        Stop = "Durdur",
        Search = "Ara",
        SearchWithKey = "Ara  ({0})",
        SearchTip = "Arama: yazdığınız her sözcük adda, açıklamada ya da komutta geçmelidir\n↑↓ seç · Enter yaz · PgUp/PgDn sayfa · Esc temizle",
        SearchTipHotkey = "{0} bu kutuyu her pencereden açar",
        ModeType = "Yaz",
        ModePaste = "Yapıştır",
        ModeKeys = "Tuş",
        ModeTip = "Komutun nasıl gönderileceği (değiştirmek için tıklayın)\n\n"
            + "Yaz: metni karakter karakter yazar. Hemen her yerde çalışır, panoyu kullanmaz.\n\n"
            + "Yapıştır: metni panoya koyup {0} tuşlarına basar. Uzun komutlarda daha hızlıdır; yazarken karakter kayboluyorsa bunu deneyin.\n\n"
            + "Tuş: gerçek tuşlara basar ({1} klavye). Yazılan karakterleri kabul etmeyen sanal makine ve sunucu konsolları içindir.",
        AddTip = "Ayarlar: komut ekle, düzenle, sil\n\nTek bir komutu doğrudan düzenlemek için ona sağ tıklayın",
        ClipClearTip = "Listedeki metinleri siler. Geçmiş açık kalır.",
        HideTip = "Tepsiye gizle (geri getirmek için tepsideki CmdOps simgesine tıklayın)",
        CloseTip = "Kapat",
        PreviousGroup = "Önceki grup",
        NextGroup = "Sonraki grup",
        PreviousPage = "Önceki sayfa",
        NextPage = "Sonraki sayfa",
        TypeClipboard = "Panoyu yaz",
        TypeClipboardTip = "Panonuzdaki metni etkin pencereye yazar",
        AllGroups = "Tümü",
        NoMatches = "Eşleşme yok · komut ekle",
        NoCommands = "Henüz komut yok · bir tane ekle",
        RightClickToEdit = "Düzenlemek için sağ tıklayın",
        SecretTip = "Gizli: panoya hiç konmadan yazılır",
        ClipTab = "Pano",
        ClipTabTip = "Son kopyaladığınız metinler. Birine tıklayınca etkin pencereye yazılır.\n\n"
            + "Yalnızca bellekte tutulur; CmdOps kapanınca silinir. Seçenekler için sağ tıklayın.",
        ClipOff = "Pano geçmişi kapalı · açmak için tıklayın",
        ClipEmpty = "Henüz bir şey kopyalanmadı",
        ClipNoMatches = "Panoda eşleşme yok",
        ClipRightClick = "Seçenekler için sağ tıklayın",
        ClipLines = "{0} satır",
        ClipKeep = "Kalıcı komut olarak ekle…",
        ClipDelete = "Geçmişten sil",
        ClipClear = "Tümünü temizle",
        ClipTurnOn = "Pano geçmişini aç",
        ClipTurnOff = "Pano geçmişini kapat",
        TrayHide = "Gizle",
        TrayShow = "Göster",
        TrayAdd = "Komut ekle…",
        TrayReload = "Yenile",
        TrayLanguage = "Dil",
        TrayExit = "Çıkış",

        // ----- Warnings in the header -----
        NoTarget = "Hedef pencere yok",
        FocusNotReturned = "Odak geri dönmedi",
        ClipboardBusy = "Pano meşgul",
        CannotCreate = "commands.txt oluşturulamadı",
        CannotSave = "commands.txt kaydedilemedi",
        Stopped = "Durduruldu",
        WindowChanged = "Pencere değişti: yazma durduruldu",
        Blocked = "Engellendi: pencere yönetici olarak mı açık?",
        AdminWindow = "Yönetici penceresine yazılamıyor",
        KeysHeld = "Önce Ctrl, Alt ve Shift tuşlarını bırakın",
        CannotType = "Tuş modu {0} karakterini yazamıyor",
        CannotTypeSecret = "Tuş modu bu gizli metni yazamıyor",
        ShortcutInUse = "Kısayol kullanımda: {0}",
        CannotUnlock = "Bu gizli komut bu bilgisayarda açılamıyor",

        // ----- Command editor -----
        EditorTitle = "CmdOps komutları",
        Filter = "Süz",
        NewCommand = "Yeni komut",
        EditHeading = "Düzenle: {0}",
        MoveUpTip = "Grubu içinde yukarı taşı",
        MoveDownTip = "Grubu içinde aşağı taşı",
        OpenInNotepad = "Not Defteri'nde aç",
        OpenInNotepadTip = "commands.txt dosyasını metin olarak düzenleyin",
        LanguageTip = "Dil: English'e geç",
        NameLabel = "Düğmedeki ad",
        NameHint = "Logları izle",
        NameInfo = "Düğmede görünen yazı. Arama önce ada bakar.",
        DescriptionLabel = "Açıklama (isteğe bağlı)",
        DescriptionHint = "Son 100 satır, sonra canlı",
        DescriptionInfo = "Komutun ne işe yaradığı. Düğmenin üzerine gelince görünür, terminale yazılmaz. Arama burada da arar.\n\n"
            + "Dosyada açık durur; buraya parola yazmayın.",
        CommandLabel = "Komut",
        CommandInfo = "Yazılacak metin; olduğu gibi gönderilir. Tırnak, $, | ve süslü parantez için kaçış gerekmez.\n\n"
            + "Enter'a hiç basılmaz. Komutu okur, kendiniz çalıştırırsınız.\n\n"
            + "Sondaki boşluk korunur; imleç, sonra yazacağınız şey için orada bekler.",
        InsertCursor = "{cursor} ekle",
        InsertCursorTip = "Yazma imlecinin olduğu yere {cursor} koyar.\n\n"
            + "Komut yazıldıktan sonra imleç o noktaya geri döner. Örneğin docker exec -it {cursor} bash "
            + "yazıldığında imleç, konteyner adının gireceği yerde bekler.",
        SecretToggle = "Gizli",
        SecretInfo = "Parola ve anahtarlar içindir.\n\n"
            + "Panelde ve listede noktalarla gösterilir, aramaya girmez ve panoya hiç konmadan yazılır. Burada da gizlidir; göz simgesine tıklayınca görünür.\n\n"
            + "Dosyada Windows hesabınıza özel şifreli saklanır; Not Defteri'nde, başka bir bilgisayarda ya da başka bir kullanıcıyla okunamaz.\n\n"
            + "Parola sorulan yerde kullanın: sıradan bir komut satırına yazılırsa terminal onu ekranda gösterir.",
        HintPlain = "Yazıldığı gibi gönderilir. Enter'a hiç basılmaz.",
        HintTrailingSpace = "Boşlukla bitiyor: imleç bir sonraki sözcük için orada bekler.",
        HintCursor = "Komut yazıldıktan sonra imleç {cursor} yerine döner.",
        HintSecret = "Windows hesabınıza özel şifreli saklanır. Noktalarla gösterilir, panoya konmaz.",
        SecretNewCue = "Parolayı ya da anahtarı yazın",
        SecretUnreadableCue = "Bu bilgisayarda okunamıyor. Yeniden yazın",
        ShowSecretTip = "Gizli metni göster",
        HideSecretTip = "Gizli metni sakla",
        GroupLabel = "Grup (isteğe bağlı)",
        GroupInfo = "Aynı gruptaki komutlar panelde bir sekmeyi paylaşır.\n\n"
            + "Yeni bir ad yazın ya da var olan gruplardan birine tıklayın. Hiçbir gruba girmeyecek komut için boş bırakın.",
        MatchLabel = "Pencere başlığında şu geçince bu grubu göster",
        MatchInfo = "Öndeki pencerenin başlığında ya da program adında bu metin geçerse panel kendiliğinden bu gruba geçer.\n\n"
            + "Birden fazla metni noktalı virgülle ayırın, örneğin: prod; live",
        HotkeyLabel = "Kısayol (isteğe bağlı)",
        HotkeyCue = "Buraya tıklayıp tuşlara basın",
        HotkeyInfo = "Bu tuş birleşimine herhangi bir pencerede basınca komut oraya yazılır.\n\n"
            + "Ctrl, Alt ya da Win içermelidir. Kutuya tıklayıp tuşlara basın; Backspace temizler.",
        Clear = "Temizle",
        ClearTip = "Kısayolu kaldır",
        Delete = "Sil",
        DeleteAll = "Tüm komutları sil",
        ReallyDeleteAll = "{0} komut silinsin mi?",
        AllDeleted = "Tüm komutlar silindi",
        Back = "Geri",
        BackTip = "Panele dön (Esc)",
        ReallyDelete = "Emin misiniz?",
        Add = "Ekle",
        Save = "Kaydet",
        Added = "Eklendi: {0}",
        Saved = "Kaydedildi",
        Deleted = "Silindi: {0}",
        UnsavedEsc = "Kaydedilmemiş değişiklik var: çıkmak için yeniden basın",

        // ----- Why a command can't be saved -----
        GiveName = "Komuta bir ad verin",
        NameNoEquals = "Ad = içeremez",
        NameNoStart = "Ad # ya da [ ile başlayamaz",
        NameNoAttribute = "Ad, | ardından kısayol ya da secret ile bitemez",
        TypeCommand = "Gönderilecek komutu yazın",
        TypeSecret = "Saklanacak gizli metni yazın",
        GroupBadChars = "Grup [ ] = ya da @ içeremez",
        GroupNoHash = "Grup # ile başlayamaz",
        ShortcutNeedsModifier = "Kısayolda Ctrl, Alt ya da Win olmalıdır",
        ShortcutOpensSearch = "{0} zaten arama kutusunu açıyor",
        ShortcutUsedBy = "{0} zaten şu komutta kullanılıyor: {1}",
    };

    public static Texts For(Language language) => language == Language.Turkish ? Turkish : English;

    // ----- Panel -----
    public string DragToMove { get; private set; } = "Drag to move";
    public string TypingClickToStop { get; private set; } = "Typing… click to stop";
    public string Stop { get; private set; } = "Stop";
    public string Search { get; private set; } = "Search";
    public string SearchWithKey { get; private set; } = "Search  ({0})";
    public string SearchTip { get; private set; } = "Search: every word must appear in the name, the description or the command\n↑↓ select · Enter type it · PgUp/PgDn page · Esc clear";
    public string SearchTipHotkey { get; private set; } = "{0} opens this box from any window";
    public string ModeType { get; private set; } = "Type";
    public string ModePaste { get; private set; } = "Paste";
    public string ModeKeys { get; private set; } = "Keys";
    public string ModeTip { get; private set; } = "How commands are sent (click to change)\n\n"
        + "Type: types the text character by character. Works almost everywhere and doesn't use the clipboard.\n\n"
        + "Paste: copies the text and presses {0}. Faster for long commands; try it when typing drops characters.\n\n"
        + "Keys: presses real keys ({1} keyboard). For virtual machine and server consoles that ignore typed characters.";
    public string AddTip { get; private set; } = "Settings: add, edit and delete commands\n\nRight-click a command to edit just that one";
    public string ClipClearTip { get; private set; } = "Deletes the texts in the list. The history stays on.";
    public string HideTip { get; private set; } = "Hide to the tray (click the CmdOps tray icon to bring it back)";
    public string CloseTip { get; private set; } = "Close";
    public string PreviousGroup { get; private set; } = "Previous group";
    public string NextGroup { get; private set; } = "Next group";
    public string PreviousPage { get; private set; } = "Previous page";
    public string NextPage { get; private set; } = "Next page";
    public string TypeClipboard { get; private set; } = "Type clipboard";
    public string TypeClipboardTip { get; private set; } = "Types the text on your local clipboard into the active window";
    public string AllGroups { get; private set; } = "All";
    public string NoMatches { get; private set; } = "No matches · add a command";
    public string NoCommands { get; private set; } = "No commands yet · add one";
    public string RightClickToEdit { get; private set; } = "Right-click to edit";
    public string SecretTip { get; private set; } = "Secret: typed without ever touching the clipboard";
    public string ClipTab { get; private set; } = "Clipboard";
    public string ClipTabTip { get; private set; } = "The texts you copied last. Click one to type it into the active window.\n\n"
        + "Kept in memory only, and gone when CmdOps closes. Right-click for options.";
    public string ClipOff { get; private set; } = "Clipboard history is off · click to turn it on";
    public string ClipEmpty { get; private set; } = "Nothing copied yet";
    public string ClipNoMatches { get; private set; } = "No matches on the clipboard";
    public string ClipRightClick { get; private set; } = "Right-click for options";
    public string ClipLines { get; private set; } = "{0} lines";
    public string ClipKeep { get; private set; } = "Add as a command…";
    public string ClipDelete { get; private set; } = "Delete from the history";
    public string ClipClear { get; private set; } = "Clear all";
    public string ClipTurnOn { get; private set; } = "Turn clipboard history on";
    public string ClipTurnOff { get; private set; } = "Turn clipboard history off";
    public string TrayHide { get; private set; } = "Hide";
    public string TrayShow { get; private set; } = "Show";
    public string TrayAdd { get; private set; } = "Add a command…";
    public string TrayReload { get; private set; } = "Reload";
    public string TrayLanguage { get; private set; } = "Language";
    public string TrayExit { get; private set; } = "Exit";

    // ----- Warnings in the header -----
    public string NoTarget { get; private set; } = "No target window";
    public string FocusNotReturned { get; private set; } = "Focus not returned";
    public string ClipboardBusy { get; private set; } = "Clipboard busy";
    public string CannotCreate { get; private set; } = "Cannot create commands.txt";
    public string CannotSave { get; private set; } = "Cannot save commands.txt";
    public string Stopped { get; private set; } = "Stopped";
    public string WindowChanged { get; private set; } = "Window changed: typing stopped";
    public string Blocked { get; private set; } = "Blocked: is the window running as admin?";
    public string AdminWindow { get; private set; } = "Can't type into an administrator window";
    public string KeysHeld { get; private set; } = "Release Ctrl, Alt and Shift first";
    public string CannotType { get; private set; } = "Keys mode can't type {0}";
    public string CannotTypeSecret { get; private set; } = "Keys mode can't type this secret";
    public string ShortcutInUse { get; private set; } = "Shortcut in use: {0}";
    public string CannotUnlock { get; private set; } = "Can't unlock this secret on this PC";

    // ----- Command editor -----
    public string EditorTitle { get; private set; } = "CmdOps commands";
    public string Filter { get; private set; } = "Filter";
    public string NewCommand { get; private set; } = "New command";
    public string EditHeading { get; private set; } = "Edit: {0}";
    public string MoveUpTip { get; private set; } = "Move up within its group";
    public string MoveDownTip { get; private set; } = "Move down within its group";
    public string OpenInNotepad { get; private set; } = "Open in Notepad";
    public string OpenInNotepadTip { get; private set; } = "Edit commands.txt as text";
    public string LanguageTip { get; private set; } = "Language: switch to Türkçe";
    public string NameLabel { get; private set; } = "Name on the button";
    public string NameHint { get; private set; } = "Follow logs";
    public string NameInfo { get; private set; } = "The text on the button. Search looks at the name first.";
    public string DescriptionLabel { get; private set; } = "Description (optional)";
    public string DescriptionHint { get; private set; } = "Last 100 lines, then live";
    public string DescriptionInfo { get; private set; } = "What the command is for. Shown when you point at the button, never typed. Search looks here too.\n\n"
        + "It is readable in the file, so don't put a password here.";
    public string CommandLabel { get; private set; } = "Command";
    public string CommandInfo { get; private set; } = "What gets typed, exactly as written: quotes, $, pipes and braces need no escaping.\n\n"
        + "Enter is never pressed. You read the command, then run it yourself.\n\n"
        + "A space at the end is kept, so the cursor waits there for what you type next.";
    public string InsertCursor { get; private set; } = "Insert {cursor}";
    public string InsertCursorTip { get; private set; } = "Puts {cursor} where the text cursor is.\n\n"
        + "After the command is typed, the cursor goes back to that spot. For example, docker exec -it {cursor} bash "
        + "leaves the cursor where the container name goes.";
    public string SecretToggle { get; private set; } = "Secret";
    public string SecretInfo { get; private set; } = "For passwords and tokens.\n\n"
        + "Shown as dots on the panel and in the list, left out of search, and typed without ever touching the clipboard. It is hidden here too until you click the eye.\n\n"
        + "In the file it is encrypted for your Windows account, so it can't be read in Notepad, on another PC or by another user.\n\n"
        + "Use it where a password is asked for: on an ordinary command line the terminal shows what is typed.";
    public string HintPlain { get; private set; } = "Typed exactly as written. Enter is never pressed.";
    public string HintTrailingSpace { get; private set; } = "Ends with a space: the cursor waits there for the next word.";
    public string HintCursor { get; private set; } = "The cursor goes back to {cursor} after the command is typed.";
    public string HintSecret { get; private set; } = "Stored encrypted for your Windows account. Shown as dots, never on the clipboard.";
    public string SecretNewCue { get; private set; } = "Type the password or token";
    public string SecretUnreadableCue { get; private set; } = "Can't be read on this PC. Type it again";
    public string ShowSecretTip { get; private set; } = "Show the secret";
    public string HideSecretTip { get; private set; } = "Hide the secret";
    public string GroupLabel { get; private set; } = "Group (optional)";
    public string GroupHint { get; private set; } = "Docker";
    public string GroupInfo { get; private set; } = "Commands in the same group share a tab on the panel.\n\n"
        + "Type a new name or click one of the existing groups. Leave it empty for a command that belongs to no group.";
    public string MatchLabel { get; private set; } = "Show this group when the window title contains";
    public string MatchHint { get; private set; } = "prod; staging";
    public string MatchInfo { get; private set; } = "When the window in front has this text in its title or program name, the panel switches to this group by itself.\n\n"
        + "Separate several texts with a semicolon, for example: prod; live";
    public string HotkeyLabel { get; private set; } = "Shortcut (optional)";
    public string HotkeyCue { get; private set; } = "Click here, then press the keys";
    public string HotkeyInfo { get; private set; } = "Press this key combination in any window and the command is typed there.\n\n"
        + "It needs Ctrl, Alt or Win. Click the box and press the keys; Backspace clears it.";
    public string Clear { get; private set; } = "Clear";
    public string ClearTip { get; private set; } = "Remove the shortcut";
    public string Delete { get; private set; } = "Delete";
    public string DeleteAll { get; private set; } = "Delete all commands";
    public string ReallyDeleteAll { get; private set; } = "Delete all {0}?";
    public string AllDeleted { get; private set; } = "All commands deleted";
    public string Back { get; private set; } = "Back";
    public string BackTip { get; private set; } = "Back to the panel (Esc)";
    public string ReallyDelete { get; private set; } = "Really delete?";
    public string Add { get; private set; } = "Add";
    public string Save { get; private set; } = "Save";
    public string Added { get; private set; } = "Added: {0}";
    public string Saved { get; private set; } = "Saved";
    public string Deleted { get; private set; } = "Deleted: {0}";
    public string UnsavedEsc { get; private set; } = "Unsaved changes: press again to leave";

    // ----- Why a command can't be saved -----
    public string GiveName { get; private set; } = "Give the command a name";
    public string NameNoEquals { get; private set; } = "The name can't contain =";
    public string NameNoStart { get; private set; } = "The name can't start with # or [";
    public string NameNoAttribute { get; private set; } = "The name can't end with | and a shortcut or secret";
    public string TypeCommand { get; private set; } = "Type the command to send";
    public string TypeSecret { get; private set; } = "Type the secret to store";
    public string GroupBadChars { get; private set; } = "The group can't contain [ ] = or @";
    public string GroupNoHash { get; private set; } = "The group can't start with #";
    public string ShortcutNeedsModifier { get; private set; } = "A shortcut needs Ctrl, Alt or Win";
    public string ShortcutOpensSearch { get; private set; } = "{0} already opens the search box";
    public string ShortcutUsedBy { get; private set; } = "{0} is already used by {1}";
}
