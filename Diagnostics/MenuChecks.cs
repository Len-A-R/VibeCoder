using System.Windows.Controls.Primitives;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void MenuChecks(MainWindow w,ContextMenu tabs,string theme)
    {
        static void Layout(ContextMenu menu)
        {
            menu.Measure(new Size(900,900));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
        }
        void Verify(ContextMenu menu,string name)
        {
            Layout(menu);
            var border=menu.Template?.FindName("Surface",menu) as Border;
            Check(border!=null&&border.CornerRadius.TopLeft>=7&&border.Background==Paint("Paper"),
                name+" rounded menu follows "+theme+" theme");
            Check(menu.Items.OfType<MenuItem>().All(i=>i.Template==Application.Current.FindResource("MenuRow")),
                name+" menu items have shared template");
            CaptureElement(menu,"menu-"+name+"-"+theme);
        }
        Verify(tabs,"tabs");
        Check(Descendants<Image>(tabs).Count(x=>x.ActualWidth>0)==tabs.Items.Count,"tab menu renders every icon");
        var nested=new MenuItem{Header="Подменю",Items={new MenuItem{Header="Открыть"}}};
        var selected=new MenuItem{Header="Текущая раскладка",IsChecked=true};
        var disabled=new MenuItem{Header="В отдельное окно",IsEnabled=false};
        var literal=new MenuItem{Header="feature/test_branch_01",HeaderTemplate=MenuLabel,InputGestureText="Ctrl+F"};
        var commands=new ContextMenu{Items={selected,disabled,new Separator(),literal,nested}};
        Verify(commands,"commands");
        Check(Descendants<TextBlock>(literal).Any(x=>x.Text=="feature/test_branch_01")&&
            Descendants<TextBlock>(literal).Any(x=>x.Text=="Ctrl+F"),"literal underscores and gesture label");
        Check(selected.Template.FindName("Mark",selected) is FrameworkElement {Visibility:Visibility.Visible}&&
            disabled.Template.FindName("Row",disabled) is Border {Opacity:<1}&&
            nested.Template.FindName("PART_Popup",nested) is Popup,"check mark, disabled state and submenu popup");
        Verify(w.Dock.DocumentContextMenu,"doc");
        var large=new ContextMenu{MaxHeight=180};
        for(int i=0;i<40;i++)large.Items.Add(new MenuItem{Header="Пункт "+i});
        Layout(large);
        Check(large.ActualHeight<=180&&Descendants<ScrollViewer>(large).Any(s=>s.ScrollableHeight>0),"long menu scrolls within its bounds");
    }
}
