namespace VibeCoder;

internal partial class ManagerPanel
{
    void BriefIcon(object sender,RoutedEventArgs e)
    {
        if(sender is ContentControl {DataContext:FileRow row} cell)cell.Content=IconFactory.File(row);
    }
}
