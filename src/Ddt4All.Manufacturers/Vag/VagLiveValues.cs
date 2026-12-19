namespace Ddt4All.Manufacturers.Vag;

/// <summary>
/// Live values of UDS units other than the engine. Identifiers and scaling: OBDb (github.com/OBDb, CC BY-SA 4.0), values that several models
/// agree on. Not every unit has every value, and some models scale the wheel speeds differently.
/// </summary>
internal static class VagLiveValues
{
    public static readonly LiveValue[] Abs =
    [
        new(0x1800, "Wheel speed front left", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x1801, "Wheel speed front right", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x1802, "Wheel speed rear left", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x1803, "Wheel speed rear right", "km/h", 2, DivideBy: 10, Format: "0.0"),
        // newer units: all four in one record
        new(0x03E8, "Wheel speed front left (combined)", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x03E8, "Wheel speed front right (combined)", "km/h", 2, DivideBy: 10, Format: "0.0", At: 2),
        new(0x03E8, "Wheel speed rear left (combined)", "km/h", 2, DivideBy: 10, Format: "0.0", At: 4),
        new(0x03E8, "Wheel speed rear right (combined)", "km/h", 2, DivideBy: 10, Format: "0.0", At: 6),
        new(0x1816, "Brake pressure", "bar", 2, DivideBy: 100, Format: "0.00", At: 1, Signed: true),
        new(0x1804, "Steering wheel angle", "°", 2, Step: 0.4375, Format: "0.0", At: 10, Signed: true),
    ];

    public static readonly LiveValue[] Gearbox =
    [
        new(0x102B, "Clutch 1 temperature", "°C", 1),
        new(0x102C, "Clutch 2 temperature", "°C", 1),
    ];

    public static readonly LiveValue[] Climate =
    [
        new(0x2603, "Compressor speed", "rpm", 1, Step: 100),
        new(0x2604, "Compressor load", "Nm", 1, DivideBy: 10, Format: "0.0"),
        new(0x2605, "Refrigerant pressure", "bar", 1, DivideBy: 5, Format: "0.0"),
        new(0x2606, "Radiator fan", "%", 1, Step: 0.4, Format: "0.0"),
        new(0x2613, "Cabin temperature", "°C", 2, DivideBy: 10, Format: "0.0", Signed: true),
    ];

    public static readonly LiveValue[] Cluster =
    [
        new(0x220C, "Outside temperature", "°C", 1, Offset: -50, DivideBy: 2, Format: "0.0"),
        new(0x202F, "Oil temperature", "°C", 1, Offset: -58),
        new(0x2206, "Fuel level", "l", 1),
        new(0x2294, "Remaining range", "km", 2),
        new(0x2203, "Odometer", "km", 3),
    ];

    public static readonly LiveValue[] Gateway =
    [
        new(0x2A07, "Battery voltage", "V", 2, Offset: 4, DivideBy: 1000, Format: "0.00"),
        new(0x2A08, "Battery current (filtered)", "A", 3, Offset: -3000, DivideBy: 1000, Format: "0.0"),
        new(0x2A0B, "Battery temperature", "°C", 1, Offset: -40),
        new(0x2A0C, "Battery charge", "%", 1),
    ];

    public static readonly LiveValue[] Steering = [new(0x1812, "Steering wheel angle", "°", 2, DivideBy: 8, Format: "0.0", Signed: true)];

    public static readonly LiveValue[] AllWheelDrive =
    [
        new(0x2B1B, "Wheel speed front left", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x2B1C, "Wheel speed front right", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x2B1D, "Wheel speed rear left", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x2B1E, "Wheel speed rear right", "km/h", 2, DivideBy: 10, Format: "0.0"),
        new(0x2BE6, "Coupling current", "A", 2, DivideBy: 1000, Format: "0.00"),
    ];
}
