namespace Vader.Protocol;

// A 7-byte stick block at 109 / 116 (type, centre dead zone, P1 x/y, P2 x/y, end) and a 12-byte
// extension at 790 / 802 (type copy, 9 output samples, shape, edge dead zone).
// A 7-byte trigger block at 123 / 130 (type, zero, P1 x/y, P2 x/y, end); the pad applies the points
// only under type 3.
public sealed partial class ProfileBlock
{
    private const int StickIndex = 109;
    private const int StickBytes = 7;
    private const int StickExtensionIndex = 790;
    private const int StickExtensionBytes = 12;
    private const int StickCentre = 1;
    private const int StickP1X = 2;
    private const int StickP1Y = 3;
    private const int StickP2X = 4;
    private const int StickP2Y = 5;
    private const int ExtensionSamples = 1;
    private const int ExtensionShape = 10;
    private const int ExtensionEdge = 11;
    // The centre can also encode anti-deadzone; the edge has only a positive range here.
    private const int StickDeadzoneMax = 50;
    private const int StickAntiDeadzoneMax = 100;
    // 127 = the stick goes to Space Station's PC side, so the pad's own output is all dead zone.
    private const byte KeyboardCentre = 127;
    // Shape 0 square, 1 circle.
    private const int CircleShape = 1;

    private const int TriggerIndex = 123;
    private const int TriggerBytes = 7;
    private const int TriggerZero = 1;
    private const int TriggerP1X = 2;
    private const int TriggerP2X = 4;
    private const int TriggerEndField = 6;
    // Type 0 with Space Station's range left the XInput trigger unchanged; type 3 is the custom curve.
    private const byte TriggerCustomType = 3;
    // Space Station keeps start and end at least this far apart, of 255.
    public const int TriggerMinRange = 64;
    private const int TriggerMax = 255;

    // In percent of the stick's travel.
    public int StickDeadzone(Side side) => Signed(Bytes[StickBlock(side) + StickCentre]);

    public int StickEdge(Side side) => Signed(Bytes[StickExtension(side) + ExtensionEdge]);

    // The preset a stick holds; a curve Space Station's presets cannot produce reads as Custom.
    public StickCurve StickCurveOf(Side side)
    {
        int b = StickBlock(side);
        int centre = Math.Max(0, StickDeadzone(side));
        bool endsAtFull = Bytes[b + StickP2X] == StickCurves.CalculatePoint(StickCurves.FullTravel, centre)
            && Bytes[b + StickP2Y] == StickCurves.FullTravel;
        if (!endsAtFull || !IsPresetP1X(Bytes[b + StickP1X], centre))
        {
            return StickCurve.Custom;
        }
        return Bytes[b + StickP1Y] switch
        {
            StickCurves.FactoryMid or StickCurves.Mid => StickCurve.Default,
            StickCurves.QuickY => StickCurve.Quick,
            StickCurves.SlowY => StickCurve.Slow,
            _ => StickCurve.Custom,
        };
    }

    // Custom curves may contain coordinates this editor cannot safely recalculate.
    public void SetStick(Side side, StickCurve curve, int deadzone, int edge)
    {
        if (deadzone is < -StickAntiDeadzoneMax or > StickDeadzoneMax)
        {
            throw new ArgumentOutOfRangeException(nameof(deadzone));
        }
        Percent(edge, StickDeadzoneMax);
        if (curve == StickCurve.Custom)
        {
            throw new InvalidOperationException("Choose a preset before changing the dead zone of a custom curve.");
        }
        int b = StickBlock(side);
        int x = StickExtension(side);
        var (p1, p2) = WritePresetPoints(b, curve, deadzone);
        bool plainPreset = deadzone == 0 && edge == 0;
        byte type = (byte)(plainPreset ? curve : StickCurve.Custom);
        Bytes[b] = type;
        Bytes[x] = type;
        Bytes[b + StickCentre] = unchecked((byte)deadzone);
        StickCurves.Points(deadzone, edge, p1, p2).CopyTo(Bytes, x + ExtensionSamples);
        Bytes[x + ExtensionEdge] = (byte)edge;
    }

    // A user-defined midpoint, with the other point at full travel.
    public void SetStickMidpoint(Side side, int midpoint, int deadzone, int edge)
    {
        InRange(midpoint, 0, StickCurves.FullTravel);
        if (deadzone is < -StickAntiDeadzoneMax or > StickDeadzoneMax)
        {
            throw new ArgumentOutOfRangeException(nameof(deadzone));
        }
        Percent(edge, StickDeadzoneMax);
        int b = StickBlock(side);
        int x = StickExtension(side);
        (int X, int Y) p1 = (StickCurves.Mid, midpoint);
        (int X, int Y) p2 = (StickCurves.FullTravel, StickCurves.FullTravel);
        Bytes[b] = Bytes[x] = (byte)StickCurve.Custom;
        Bytes[b + StickCentre] = unchecked((byte)deadzone);
        Bytes[b + StickP1X] = StickCurves.CalculatePoint(p1.X, Math.Max(0, deadzone));
        Bytes[b + StickP1Y] = (byte)midpoint;
        Bytes[b + StickP2X] = StickCurves.CalculatePoint(p2.X, Math.Max(0, deadzone));
        Bytes[b + StickP2Y] = StickCurves.FullTravel;
        StickCurves.Points(deadzone, edge, p1, p2).CopyTo(Bytes, x + ExtensionSamples);
        Bytes[x + ExtensionEdge] = (byte)edge;
    }

    public int StickMidpoint(Side side) => Bytes[StickBlock(side) + StickP1Y];

    // The 9 output samples (0, 12.5 .. 100 % input) the pad evaluates, as output percent.
    public int[] StickOutput(Side side)
    {
        var samples = Bytes.AsSpan(StickExtension(side) + ExtensionSamples, StickCurves.SampleCount);
        var output = new int[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            output[i] = samples[i] - StickCurves.SampleOffset;
        }
        return output;
    }

    public int StickShape(Side side) => Bytes[StickExtension(side) + ExtensionShape];

    // Written alone, the smallest change.
    public void SetStickShape(Side side, int shape)
    {
        Bytes[StickExtension(side) + ExtensionShape] = InRange(shape, 0, CircleShape);
    }

    public bool StickCentreIsKeyboard(Side side) => Bytes[StickBlock(side) + StickCentre] == KeyboardCentre;

    // 0..255 of the physical travel: the curve's points under type 3, else Space Station's zero and end.
    public int TriggerStart(Side side) => Bytes[TriggerBlock(side) + (TriggerIsCustom(side) ? TriggerP1X : TriggerZero)];

    public int TriggerEnd(Side side) => Bytes[TriggerBlock(side) + (TriggerIsCustom(side) ? TriggerP2X : TriggerEndField)];

    // The full travel goes back to the factory block; any other range is a type 3 curve, 0 output up to
    // start and full output from end, with zero 0 and end 255 so the pad adds no step and no second scaling.
    public void SetTriggerRange(Side side, int start, int end)
    {
        if (start is < 0 or > TriggerMax || end is < 0 or > TriggerMax || end - start < TriggerMinRange)
        {
            throw new ArgumentOutOfRangeException(nameof(end), $"The trigger needs a range of at least {TriggerMinRange} of {TriggerMax}.");
        }
        byte[] block = start == 0 && end == TriggerMax
            ? [0, 0, 0, 0, TriggerMax, TriggerMax, TriggerMax]
            : [TriggerCustomType, 0, (byte)start, 0, (byte)end, TriggerMax, TriggerMax];
        block.CopyTo(Bytes, TriggerBlock(side));
    }

    private bool TriggerIsCustom(Side side) => Bytes[TriggerBlock(side)] == TriggerCustomType;

    // The value just moved wins and pushes the other (start 0..191, end 64..255).
    public static (int Start, int End) KeepTriggerGap(int start, int end, bool startMoved)
    {
        if (end - start >= TriggerMinRange)
        {
            return (start, end);
        }
        if (startMoved)
        {
            int s = Math.Clamp(start, 0, TriggerMax - TriggerMinRange);
            return (s, s + TriggerMinRange);
        }
        int e = Math.Clamp(end, TriggerMinRange, TriggerMax);
        return (e - TriggerMinRange, e);
    }

    // The recorded factory value 63, Space Station's 64, or either moved by the dead zone.
    private static bool IsPresetP1X(int p1x, int centre)
    {
        return p1x is StickCurves.FactoryMid or StickCurves.Mid
            || p1x == StickCurves.CalculatePoint(StickCurves.Mid, centre)
            || p1x == StickCurves.CalculatePoint(StickCurves.FactoryMid, centre);
    }

    private ((int X, int Y) P1, (int X, int Y) P2) WritePresetPoints(int b, StickCurve curve, int deadzone)
    {
        var p1 = StickCurves.Preset(curve);
        (int X, int Y) p2 = (StickCurves.FullTravel, StickCurves.FullTravel);
        Bytes[b + StickP1X] = StickCurves.CalculatePoint(p1.X, Math.Max(0, deadzone));
        Bytes[b + StickP1Y] = (byte)p1.Y;
        Bytes[b + StickP2X] = StickCurves.CalculatePoint(p2.X, Math.Max(0, deadzone));
        Bytes[b + StickP2Y] = (byte)p2.Y;
        return (p1, p2);
    }

    private static int StickBlock(Side side) => StickIndex + StickBytes * (int)side;

    private static int StickExtension(Side side) => StickExtensionIndex + StickExtensionBytes * (int)side;

    private static int TriggerBlock(Side side) => TriggerIndex + TriggerBytes * (int)side;
}
