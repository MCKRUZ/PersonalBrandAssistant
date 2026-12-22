namespace PBA.Domain.Enums;

/// <summary>The retention class that decides when a Format Predictor row is deleted.</summary>
public enum RetentionClass
{
    Own = 0,
    Derived = 1,
    Metadata = 2,
    Statistics = 3,
    Text = 4
}
