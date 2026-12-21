using System.Windows.Media.Imaging;

namespace VibeCoder;

public partial class MainWindow
{
    // One frozen image per symbol in the current theme, shared by tabs and their menu.
    readonly Dictionary<string,ImageSource> tabIcons=[];

    static (string Symbol,string Description) TabType(PageState page)=>page.Kind switch
    {
        Kind.Chat when page.Agent is "Codex" or "Claude" or "Kimi"=>(page.Agent,"Чат с "+page.Agent),
        Kind.Chat=>("chat","Диалог"),
        Kind.Note=>("note","Заметка"),
        Kind.Issue=>("ticket","Задача Jira"),
        Kind.Guide=>("home","Начальная страница"),
        Kind.Library=>("library","Инструкции и шаблоны"),
        Kind.Git=>("branch","Локальные изменения"),
        Kind.GitGraph=>("branch","Граф коммитов"),
        Kind.ProjectMap=>("diagram","Карта проекта"),
        Kind.ProjectFile=>("code","Файл проекта"),
        Kind.FileManager=>("directory","Файловый менеджер"),
        Kind.Monitor=>("monitor","Диспетчер агентов"),
        Kind.Result=>ResultType(page.Result),
        _=>("file","Документ")
    };

    internal static (string Symbol,string Description) ResultType(ResultFile? file)=>file?.Format switch
    {
            "pdf"=>("pdf","Документ PDF"),
            "chart"=>("chart","График"),
            "mermaid"=>("diagram","Диаграмма"),
            "html" or "mcp"=>("window","Интерактивный макет"),
            "javascript" or "css"=>("code","Исходный код"),
            "markdown" or "text"=>("document","Текстовый документ"),
            "mp3" or "wav" or "ogg"=>("audio","Аудио"),
            "mp4" or "webm" or "mov"=>("video","Видео"),
            "svg"=>("image","Векторное изображение"),
            _ when file?.Picture==true=>("image","Изображение"),
            _=>("file","Результат")
    };

    internal ImageSource TabIcon(string symbol)
    {
        if(tabIcons.TryGetValue(symbol,out var cached))return cached;
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open())
        {
            // Fixed view box so small and wide shapes share the same baseline.
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,24,24));
            if(symbol is "Codex" or "Claude" or "Kimi")
            {
                var logo=new BitmapImage(new Uri("pack://application:,,,/Assets/"+symbol.ToLowerInvariant()+".png"));
                if(symbol=="Kimi")dc.DrawRoundedRectangle(Brushes.White,null,new Rect(0,0,24,24),5,5);
                dc.DrawImage(logo,symbol=="Kimi"?new Rect(2,2,20,20):new Rect(0,0,24,24));
            }
            else
            {
                var (color,path)=symbol switch
                {
                    "home"=>("Brand","M2,11 L12,2 L22,11 M5,9 V21 H10 V14 H14 V21 H19 V9"),
                    "folder"=>("Warning","M2,7 Q2,5 4,5 H9 L11,7 H20 Q22,7 22,9 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M2,10 H22"),
                    "directory"=>("Warning","M2,18 V5 H9 L11,7 H19 V10 M2,19 L5,10 H22 L19,19 Z"),
                    "note"=>("Warning","M6,2.5 H18 Q20,2.5 20,5 V15 L14,21 H6 Q4,21 4,19 V5 Q4,2.5 6,2.5 Z M14,21 V15 H20 M8,7.5 H16 M8,11 H13"),
                    "ticket"=>("SyntaxFunction","M4,4 H20 Q22,4 22,6 V9 A3,3 0 0 0 22,15 V18 Q22,20 20,20 H4 Q2,20 2,18 V15 A3,3 0 0 0 2,9 V6 Q2,4 4,4 Z M8,12 L11,15 L16,9"),
                    "chat"=>("Brand","M6,3 H18 Q21,3 21,6 V15 Q21,18 18,18 H10 L4,22 V17 Q2,17 2,14 V6 Q2,3 6,3 Z M7,9 H16 M7,13 H13"),
                    "library"=>("SyntaxKeyword","M3,4 Q8,3 12,6 Q16,3 21,4 V20 Q16,19 12,21 Q8,19 3,20 Z M12,6 V21"),
                    "monitor"=>("SyntaxKeyword","M2,12 H6 L10,3 L14,21 L18,12 H22"),
                    "branch"=>("SyntaxNumber",BranchIcon),
                    "tag"=>("SyntaxProperty","M3,4 H13 L22,13 L13,22 L3,12 Z M7,8 A1,1 0 1 1 9,8 A1,1 0 1 1 7,8 Z"),
                    "remote"=>("SyntaxFunction","M6,18 A4,4 0 0 1 6,10 A6,6 0 0 1 18,9 A4.5,4.5 0 0 1 18,18 Z"),
                    "stash"=>("Warning","M3,4 H21 V9 H3 Z M5,9 V20 H19 V9 M9,13 H15"),
                    "image"=>("Green","M4,3.5 H20 Q22,3.5 22,6 V18 Q22,20.5 20,20.5 H4 Q2,20.5 2,18 V6 Q2,3.5 4,3.5 Z M3,17 L9,10 L14,16 L17,13 L21,17 M15,8 H16"),
                    "chart"=>("SyntaxFunction","M3,3 V21 H22 M8,16 V11 M13,16 V5 M18,16 V8"),
                    "diagram"=>("SyntaxKeyword","M8,2 H16 V8 H8 Z M12,8 V12 M5,15 V12 H19 V15 M2,15 H8 V21 H2 Z M16,15 H22 V21 H16 Z"),
                    "window"=>("SyntaxProperty","M4,4 H20 Q22,4 22,6 V18 Q22,20 20,20 H4 Q2,20 2,18 V6 Q2,4 4,4 Z M2,9 H22 M6,6.5 H7 M9,6.5 H10"),
                    "code"=>("SyntaxProperty","M7,6 L2,12 L7,18 M17,6 L22,12 L17,18 M14,3 L10,21"),
                    "audio"=>("SyntaxKeyword","M9,17 V5 L20,3 V15 M9,18 A3.5,3 0 1 1 2,18 A3.5,3 0 1 1 9,18 Z M20,15 A3.5,3 0 1 1 13,15 A3.5,3 0 1 1 20,15 Z"),
                    "video"=>("SyntaxConstant","M4,5 H14 Q16,5 16,7 V17 Q16,19 14,19 H4 Q2,19 2,17 V7 Q2,5 4,5 Z M16,10 L22,6 V18 L16,14 Z"),
                    "pdf"=>("Error","M4,3 H14 L20,9 V21 H4 Z M14,3 V9 H20 M7,17 Q12,16 11,9 Q11,14 17,16 Q11,14 7,17"),
                    "document"=>("SyntaxProperty","M4,2 H14 L20,8 V22 H4 Z M14,2 V8 H20 M8,12 H16 M8,16 H14"),
                    _=>("Muted","M4,2 H14 L20,8 V22 H4 Z M14,2 V8 H20")
                };
                var pen=new Pen(Paint(color),2){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
                dc.DrawGeometry(null,pen,Geometry.Parse(path));
            }
        }
        var image=new DrawingImage(drawing);
        image.Freeze();
        return tabIcons[symbol]=image;
    }
}
