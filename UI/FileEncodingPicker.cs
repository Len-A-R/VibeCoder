using System.Windows.Automation;

namespace VibeCoder;

internal sealed class FileEncodingPicker:ComboBox
{
    static readonly GitEncoding[] choices=[new("Авто",0),..GitEncoding.All,new("UTF-16 LE",1200),new("UTF-16 BE",1201)];
    readonly Store store;
    string key="";
    bool updating;
    internal int CodePage=>SelectedItem is GitEncoding encoding?encoding.CodePage:0;
    internal event Action? EncodingChanged;
    internal FileEncodingPicker(Store db)
    {
        store=db;
        SetResourceReference(StyleProperty,typeof(ComboBox));
        ItemsSource=choices;SelectedIndex=0;
        FontSize=12;Width=116;VerticalAlignment=VerticalAlignment.Center;
        Margin=new Thickness(5,0,1,0);ToolTip="Кодировка просмотра";
        AutomationProperties.SetName(this,"Кодировка просмотра");
        SelectionChanged+=(_,_)=>{
            if(updating||key=="")return;
            store.Set(key,CodePage.ToString(System.Globalization.CultureInfo.InvariantCulture));
            EncodingChanged?.Invoke();
        };
    }

    internal int ForFile(string path)
    {
        key="viewer/encoding/"+Path.GetFullPath(path).ToUpperInvariant();
        int.TryParse(store.Get(key),out int saved);
        updating=true;
        try{SelectedItem=choices.FirstOrDefault(e=>e.CodePage==saved)??choices[0];}
        finally{updating=false;}
        return CodePage;
    }

    internal void Decoded(int actual)
    {
        string label=choices.FirstOrDefault(e=>e.CodePage==actual)?.Label??actual.ToString();
        ToolTip="Кодировка просмотра · "+label+"\nВыбор сохраняется для этого файла. Содержимое на диске не меняется.";
    }
}
