namespace VibeCoder;

// One sticker of the built-in library. A value is a Unicode symbol, so an older client still shows a symbol for it.
// Stickers of one group replace each other on a topic (priority 2 replaces priority 1); stickers without a group add up.
public sealed record StickerKind(string Value,string Label,string Group="",string Color="");

public static class MapStickers
{
    public const double Small=30,Medium=46,Large=72,Huge=110;
    public static readonly double[] Sizes=[Small,Medium,Large,Huge];

    public static readonly (string Title,StickerKind[] Items)[] Sections=[
        ("Приоритет",[
            new("①","Приоритет 1","priority"),new("②","Приоритет 2","priority"),new("③","Приоритет 3","priority"),
            new("④","Приоритет 4","priority"),new("⑤","Приоритет 5","priority"),
            new("▲","Высокий приоритет","priority"),new("▼","Низкий приоритет","priority")]),
        ("Готовность",[
            new("○","Готово на 0%","progress"),new("◔","Готово на 25%","progress"),new("◑","Готово на 50%","progress"),
            new("◕","Готово на 75%","progress"),new("●","Готово на 100%","progress")]),
        ("Статус",[
            new("▶","В работе","status"),new("⏸","Пауза","status"),new("⏳","Ожидание","status"),
            new("✓","Готово","status"),new("✗","Отменено","status"),new("⛔","Блокер","status")]),
        ("Отметки",[
            new("★","Звезда"),new("♥","Сердце"),new("!","Важно"),new("?","Вопрос"),new("💡","Идея"),new("⚠","Риск"),
            new("🐞","Ошибка"),new("🎯","Цель"),new("⏰","Срок"),new("🔍","Проверить"),new("📌","Закреплено"),new("🔥","Срочно"),
            new("❄","Заморожено"),new("👍","Согласовано"),new("👎","Отклонено"),new("💬","Обсудить"),new("🔒","Закрыто"),
            new("📎","Вложение"),new("🚀","Запуск"),new("₽","Деньги"),new("☀","Солнце"),new("◆","Ромб"),new("✎","Карандаш")]),
        ("Люди",[new("👤","Исполнитель"),new("👥","Команда"),new("👑","Ответственный")]),
        ("Стрелки",[new("→","Вправо"),new("←","Влево"),new("↑","Вверх"),new("↓","Вниз"),new("↗","Рост"),new("↻","Повторить")]),
        ("Флажки",[
            new("⚑","Красный флажок","flag"),new("⚑","Оранжевый флажок","flag","#F76B15"),new("⚑","Жёлтый флажок","flag","#FFC53D"),
            new("⚑","Зелёный флажок","flag","#30A46C"),new("⚑","Синий флажок","flag","#3E63DD"),new("⚑","Фиолетовый флажок","flag","#8E4EC6")])];

    public static IEnumerable<StickerKind> All=>Sections.SelectMany(s=>s.Items);

    // Flags differ only by colour. For every other sticker the colour is just its look.
    public static bool Same(MapArt art,StickerKind kind)=>art.Kind=="sticker"&&art.Value==kind.Value&&(kind.Group!="flag"||art.Color==kind.Color);
    public static StickerKind? Find(MapArt art)=>art.Kind!="sticker"?null:
        All.FirstOrDefault(k=>Same(art,k))??All.FirstOrDefault(k=>k.Value==art.Value);
    public static string Group(MapArt art)=>Find(art)?.Group??"";

    // Puts the sticker on a topic: a sticker of the same group is replaced in place, keeping its size and position.
    public static MapArt[] Put(MapArt[] objects,StickerKind kind,double size,int side)
    {
        if(objects.Any(o=>Same(o,kind)))return objects;
        var list=objects.ToList();
        int index=kind.Group==""?-1:list.FindIndex(o=>o.Kind=="sticker"&&Group(o)==kind.Group);
        if(index>=0)list[index]=list[index] with{Value=kind.Value,Color=kind.Color};
        else list.Add(new("sticker",kind.Value,size,side,kind.Color));
        return list.ToArray();
    }
    // Removes this sticker, or every sticker when kind is null.
    public static MapArt[] Remove(MapArt[] objects,StickerKind? kind)=>
        objects.Where(o=>kind==null?o.Kind!="sticker":!Same(o,kind)).ToArray();
}

public sealed partial class AnswerMap
{
    // metadata Target 3 puts the sticker of Details.Art[0] on every selected topic, Target 4 removes it
    // (an empty value removes all stickers). One edit, so one step of undo for the whole selection.
    static MapDetails ApplySticker(MapDetails data,MapEdit edit)
    {
        var art=edit.Style?.Details?.Art is [var single]?single:throw new IOException("Выберите стикер.");
        if(art.Kind!="sticker"||art.Value.Length>24||art.Value.Any(char.IsControl))throw new IOException("Выберите стикер.");
        var kind=art.Value==""?null:MapStickers.All.FirstOrDefault(k=>MapStickers.Same(art,k))??new StickerKind(art.Value,art.Value,"",art.Color);
        var objects=MapCard.Objects(data);
        var next=edit.Target==3?MapStickers.Put(objects,kind??throw new IOException("Выберите стикер."),art.Size,art.Side):MapStickers.Remove(objects,kind);
        if(next.Length>24)throw new IOException("У узла уже 24 объекта.");
        return ReferenceEquals(next,objects)?data:MapCard.WithObjects(data,next);
    }
}
