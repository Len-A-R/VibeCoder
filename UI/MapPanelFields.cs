#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
using Shapes=System.Windows.Shapes;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Element=Avalonia.Controls.Control;
using Shapes=Avalonia.Controls.Shapes;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    static readonly Lazy<string[]> FontList=new(()=>SkiaSharp.SKFontManager.Default.FontFamilies
        .Where(f=>!string.IsNullOrWhiteSpace(f)&&f.Length<=120&&f.IndexOfAny(['/','\\',':','#',';','@'])<0)
        .Distinct().OrderBy(f=>f).ToArray());

    static Grid Columns(params (Element Item,double Weight)[] fields)
    {
        var grid=new Grid();
        foreach(var (item,weight) in fields)
        {
            SetColumn(item,grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=weight==0?GridLength.Auto:new GridLength(weight,GridUnitType.Star)});
            grid.Children.Add(item);
        }
        return grid;
    }
    void Section(StackPanel form,string title)
    {
        if(form.Children.Count>0)form.Children.Add(new Border{Height=1,Background=color("Edge"),Margin=new Thickness(3,10,3,7)});
        var label=Label(title,"Ink",true);
        label.FontSize=13.5;label.Margin=new Thickness(3,5,3,6);form.Children.Add(label);
    }
    void Row(StackPanel form,string title,Element field,double ratio=1.6)
    {
        var label=Label(title,"Ink");label.VerticalAlignment=VerticalAlignment.Center;
        form.Children.Add(Columns((label,1),(field,ratio)));
    }

    ComboBox SelectValue(string title,string[] items,int selected,Action<int> change)
    {
        var list=new ComboBox{ItemsSource=items,SelectedIndex=selected,FontSize=12,MinWidth=0,MinHeight=29,
            HorizontalAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,
            Margin=new Thickness(2),MaxDropDownHeight=330,Padding=new Thickness(6,3,4,3)};
        AutomationProperties.SetName(list,title);
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedIndex>=0&&list.SelectedIndex!=selected&&!Blocked)change(list.SelectedIndex);
        };
        return list;
    }
    ComboBox FontField(string title,string value,Action<string> action)
    {
        string[] names=["По умолчанию",..FontList.Value];
        if(value!=""&&!names.Contains(value))names=[..names,value];
        return SelectValue(title,names,value==""?0:Array.IndexOf(names,value),index=>action(index==0?"":names[index]));
    }
    ComboBox ThicknessField(string title,int width,Action<int> action)=>
        SelectValue(title,["Авто",..Enumerable.Range(1,10).Select(i=>i+" px")],width,action);

    void Switch(StackPanel form,string title,bool value,Action<bool> apply)
    {
        var button=Tool("",title,()=>{if(!Blocked)apply(!value);});
        button.Padding=new Thickness(2);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        var thumb=new Border{Width=14,Height=14,Background=Brushes.White,CornerRadius=new CornerRadius(7),
            HorizontalAlignment=value?HorizontalAlignment.Right:HorizontalAlignment.Left};
        var track=new Border{Width=32,Height=18,CornerRadius=new CornerRadius(10),Padding=new Thickness(2),
            Background=color(value?"Brand":"Muted"),Opacity=value?1:.6,Child=thumb,VerticalAlignment=VerticalAlignment.Center};
        button.Content=Columns((Label(title,"Ink"),1),(track,0));
        form.Children.Add(button);
    }
    static SolidColorBrush Solid(string hex)=>new(Color.FromRgb(Convert.ToByte(hex[1..3],16),
        Convert.ToByte(hex[3..5],16),Convert.ToByte(hex[5..7],16)));

    // Expand the palette in place, keeping the selected object and scroll position.
    Button ColorField(string title,string value)
    {
        var swatch=Tool("",title,()=>{
            if(Blocked)return;
            colorField=colorField==title?null:title;UpdateInspector(true);
        },colorField==title);
        swatch.Margin=new Thickness(2);swatch.Padding=new Thickness(3);
        swatch.HorizontalContentAlignment=HorizontalAlignment.Stretch;swatch.HorizontalAlignment=HorizontalAlignment.Stretch;
        swatch.BorderBrush=color("Edge");swatch.BorderThickness=new Thickness(1);
        if(value==""){swatch.Content="Авто ▾";swatch.FontSize=11;swatch.HorizontalContentAlignment=HorizontalAlignment.Center;}
        else swatch.Content=new Border{Background=Solid(value),Height=18,CornerRadius=new CornerRadius(4)};
        return swatch;
    }
    string? colorField;
    void PaletteField(StackPanel form,string title,string value,Action<string> apply,bool dialog=false)
    {
        if(colorField!=title)return;
        void Set(string hex)
        {
            if(dialog){apply(hex);return;}
            if(Blocked)return;
            colorField=null;
            if(hex!=value)apply(hex);else UpdateInspector(true);
        }
        var colors=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=260};
        var tones=new[]{"#101721","#39465A","#69798D","#A3ADC2","#D3DCE9","#E6EBF4","#F1F4F9","#FFFFFF",
            "#C92C56","#D35032","#C77919","#20824F","#158990","#3261C7","#6846BC","#A6338C",
            "#FF7583","#FE9650","#F7CD58","#78C99E","#77DAD3","#79B5FD","#B594F5","#E994D6"};
        foreach(var tone in tones)
        {
            var item=Tool("",title+" "+tone,()=>Set(tone),tone==value);
            item.MinWidth=item.Width=30;item.MinHeight=item.Height=30;item.Padding=new Thickness(1);
            item.Content=new Border{Width=23,Height=23,Background=Solid(tone),CornerRadius=new CornerRadius(6),
                BorderBrush=color(tone==value?"Brand":"Edge"),BorderThickness=new Thickness(tone==value?2:1)};
            colors.Children.Add(item);
        }
        form.Children.Add(colors);
        var field=Input(title+" HEX",value==""?"#":value,7);field.Margin=new Thickness(2);
        void Custom()
        {
            string hex=(field.Text??"").Trim().TrimStart('#');
            if(hex.Length==6&&hex.All(Uri.IsHexDigit))Set("#"+hex.ToUpperInvariant());
            else {field.BorderBrush=color("Error");field.Focus();}
        }
        field.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Custom();}};
        form.Children.Add(Columns((Tool("Авто","Сбросить "+title,()=>Set("")),0),(field,1),(Tool("✓","Применить "+title,Custom,true),0)));
    }

    void ColorRow(StackPanel form,string title,string value,Action<string> action)
    {
        Row(form,title,ColorField(title,value),.52);
        PaletteField(form,title,value,action);
    }

    void LengthField(StackPanel form,int width,double measured,Action<int> change)
    {
        var pixels=Input("Длина в пикселях",(width==0?Math.Round(measured):width).ToString(),3);
        pixels.Margin=new Thickness(2);pixels.FontSize=12;pixels.VerticalContentAlignment=VerticalAlignment.Center;
        void Set()
        {
            if(int.TryParse(pixels.Text,out var value)&&value is >=48 and <=800)change(value);
            else {pixels.BorderBrush=color("Error");pixels.Focus();}
        }
        pixels.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Set();}};
        var fit=Tool("Подгонка","Автоматическая ширина",()=>change(0),width==0);
        fit.Padding=new Thickness(4);
        form.Children.Add(Columns((Label("Длина, px","Ink"),1),(pixels,.87),(Tool("✓","Задать ширину",Set),0),(fit,0)));
    }
}
