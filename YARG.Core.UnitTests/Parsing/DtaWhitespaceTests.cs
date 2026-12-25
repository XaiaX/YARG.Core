using System.Text;
using NUnit.Framework;
using YARG.Core.IO;

namespace YARG.Core.UnitTests.Parsing;

public sealed class DtaWhitespaceTests
{
    [TestCase("context1167")]
    [TestCase("custom_2_field")]
    public void QuotedFieldNameWithDigitsPreservesFollowingNode(string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes($"('{name}') ('name' \"Example\")");
        using var data = FixedArray<byte>.Alloc(bytes.Length);
        bytes.AsSpan().CopyTo(data.Span);
        var text = YARGDTAReader.Create(data);
        Assert.That(YARGDTAReader.StartNode(ref text), Is.True);
        Assert.That(YARGDTAReader.GetNameOfNode(ref text, false), Is.EqualTo(name));
        YARGDTAReader.EndNode(ref text);
        Assert.That(YARGDTAReader.StartNode(ref text), Is.True);
        Assert.That(YARGDTAReader.GetNameOfNode(ref text, false), Is.EqualTo("name"));
        Assert.That(YARGDTAReader.ExtractText(ref text), Is.EqualTo("Example"));
    }

    [TestCase("\n")]
    [TestCase("\r\n")]
    [TestCase("\r")]
    public void CommentsInsideAndBetweenNodesPreserveFollowingEntries(string newline)
    {
        string source = "; leading" + newline +
            "(first ; nested comment" + newline + " (name \"Semi;colon\")) ; between" + newline +
            "(second (name \"Two\")) ; trailing comment";
        byte[] bytes = Encoding.UTF8.GetBytes(source);
        using var data = FixedArray<byte>.Alloc(bytes.Length);
        bytes.AsSpan().CopyTo(data.Span);
        var text = YARGDTAReader.Create(data);
        var names = new List<string>();
        while (YARGDTAReader.StartNode(ref text))
        {
            names.Add(YARGDTAReader.GetNameOfNode(ref text, true));
            YARGDTAReader.EndNode(ref text);
        }
        Assert.That(names, Is.EqualTo(new[] { "first", "second" }));
        Assert.That(text.IsAtEnd(), Is.True);
    }
}
