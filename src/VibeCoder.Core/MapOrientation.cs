namespace VibeCoder;

public enum MapDirection { Auto, Right, Left, Down, Up }

// Each structure keeps its own layout algorithm. Only its axes are exchanged or
// reflected. Labels, attachments, manual offsets and hit boxes stay upright.
public readonly record struct MapOrientation(bool Swap,int XSign,int YSign,MapDirection Direction)
{
    public bool Vertical=>Direction is MapDirection.Down or MapDirection.Up;
    public bool Reverse=>Direction is MapDirection.Left or MapDirection.Up;
    public double Column=>Swap?AnswerMap.Height:AnswerMap.Width;
    public double Row=>Swap?AnswerMap.Width:AnswerMap.Height;
    public MapPoint World(double x,double y)=>Swap?new(y*YSign,x*XSign):new(x*XSign,y*YSign);
    public MapPoint Local(double x,double y)=>Swap?new(y*XSign,x*YSign):new(x*XSign,y*YSign);
}

public sealed partial class MapState
{
    public MapOrientation Orientation(bool compact=false)
    {
        bool down=Arrangement is "two-sided" or "vertical" or "grid" or "outline"||Arrangement=="auto"&&compact;
        bool left=Arrangement=="fishbone";
        var direction=Design.Direction==MapDirection.Auto?
            down?MapDirection.Down:left?MapDirection.Left:MapDirection.Right:Design.Direction;
        bool reverse=direction is MapDirection.Left or MapDirection.Up;
        bool swap=down!=(direction is MapDirection.Up or MapDirection.Down);
        return new(swap,!down&&left!=reverse?-1:1,down&&reverse?-1:1,direction);
    }
}
