namespace Slingshot.Game;

using Microsoft.Xna.Framework;

/// <summary>Un rectangle en coordonnées de toile virtuelle.</summary>
public readonly record struct Box(float X, float Y, float W, float H)
{
    public float Right
        => this.X + this.W;

    public float Bottom
        => this.Y + this.H;

    public Vector2 Min
        => new(this.X, this.Y);

    public Vector2 Max
        => new(this.X + this.W, this.Y + this.H);

    public Vector2 Centre
        => new(this.X + (this.W / 2), this.Y + (this.H / 2));

    public Vector2 LeftMiddle
        => new(this.X, this.Y + (this.H / 2));

    public Vector2 RightMiddle
        => new(this.X + this.W, this.Y + (this.H / 2));

    public bool Contains(Vector2 p)
        => p.X >= this.X && p.X < this.Right && p.Y >= this.Y && p.Y < this.Bottom;

    public Box Inset(float d)
        => new(this.X + d, this.Y + d, this.W - (2 * d), this.H - (2 * d));

    public Box Row(int index, float height, float gap = 0)
        => new(this.X, this.Y + (index * (height + gap)), this.W, height);
}