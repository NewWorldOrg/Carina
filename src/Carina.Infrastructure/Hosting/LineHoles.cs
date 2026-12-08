namespace Carina.Infrastructure.Hosting;

public static class LineHoles
{
    public static int In(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        int holes = 0;

        for (int at = 0; at < line.Length; at++)
        {
            if (line[at] is not '{')
            {
                continue;
            }

            bool writtenTwice = at + 1 < line.Length && line[at + 1] is '{';
            holes += writtenTwice ? 0 : 1;
            at += writtenTwice ? 1 : 0;
        }

        return holes;
    }
}
