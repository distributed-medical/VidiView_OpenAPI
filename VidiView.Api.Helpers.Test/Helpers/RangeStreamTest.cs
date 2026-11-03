using System;
using System.IO;
using System.Text;
using VidiView.Api.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace VidiView.Api.Helpers.Test.Helpers;

[TestClass]
public class RangeStreamTest
{
    static MemoryStream CreateStream(string content = "0123456789ABCDEFGHIJ")
    {
        return new MemoryStream(Encoding.ASCII.GetBytes(content));
    }

    [TestMethod]
    public void Constructor_SetsOffset_ToRequestedFromPosition()
    {
        // Arrange
        using var baseStream = CreateStream(); // Length = 20, Position = 0

        // Act
        var range = new RangeStream(baseStream, fromPosition: 5, maxLength: 10);

        // Assert
        // The range should start at the requested offset, regardless of the
        // underlying stream's current Position at the time of construction.
        Assert.AreEqual(5, range.Offset);
    }

    [TestMethod]
    public void Constructor_SetsLength_ToMaxLength_WhenWithinBounds()
    {
        using var baseStream = CreateStream(); // Length = 20

        var range = new RangeStream(baseStream, fromPosition: 5, maxLength: 10);

        Assert.AreEqual(10, range.Length);
    }

    [TestMethod]
    public void Constructor_ClampsLength_WhenMaxLengthExceedsRemainingData()
    {
        using var baseStream = CreateStream(); // Length = 20

        // Only 5 bytes remain after offset 15
        var range = new RangeStream(baseStream, fromPosition: 15, maxLength: 100);

        Assert.AreEqual(5, range.Length);
    }

    [TestMethod]
    public void Constructor_PositionsBaseStream_AtOffset()
    {
        using var baseStream = CreateStream();

        var range = new RangeStream(baseStream, fromPosition: 7, maxLength: 5);

        Assert.AreEqual(7, baseStream.Position);
    }

    [TestMethod]
    public void Read_ReturnsExpectedBytes_FromRange()
    {
        using var baseStream = CreateStream(); // "0123456789ABCDEFGHIJ"
        var range = new RangeStream(baseStream, fromPosition: 10, maxLength: 5); // "ABCDE"

        var buffer = new byte[5];
        int read = range.Read(buffer, 0, buffer.Length);

        Assert.AreEqual(5, read);
        Assert.AreEqual("ABCDE", Encoding.ASCII.GetString(buffer));
    }

    [TestMethod]
    public void Read_DoesNotReadBeyondRangeLength()
    {
        using var baseStream = CreateStream(); // "0123456789ABCDEFGHIJ"
        var range = new RangeStream(baseStream, fromPosition: 10, maxLength: 5); // "ABCDE"

        var buffer = new byte[20];
        int totalRead = 0;
        int read;
        while ((read = range.Read(buffer, totalRead, buffer.Length - totalRead)) > 0)
        {
            totalRead += read;
        }

        Assert.AreEqual(5, totalRead);
        Assert.AreEqual("ABCDE", Encoding.ASCII.GetString(buffer, 0, totalRead));
    }

    [TestMethod]
    public void Position_IsRelativeToRangeOffset()
    {
        using var baseStream = CreateStream();
        var range = new RangeStream(baseStream, fromPosition: 10, maxLength: 5);

        // Right after construction, Position within the range should be 0
        Assert.AreEqual(0, range.Position);

        var buffer = new byte[2];
        range.Read(buffer, 0, buffer.Length);

        Assert.AreEqual(2, range.Position);
    }

    [TestMethod]
    public void Seek_FromBegin_IsRelativeToOffset()
    {
        using var baseStream = CreateStream(); // "0123456789ABCDEFGHIJ"
        var range = new RangeStream(baseStream, fromPosition: 10, maxLength: 5); // "ABCDE"

        range.Seek(2, SeekOrigin.Begin);

        var buffer = new byte[1];
        range.Read(buffer, 0, 1);

        Assert.AreEqual("C", Encoding.ASCII.GetString(buffer));
    }

    [TestMethod]
    public void Constructor_Throws_WhenMaxLengthIsNotPositive()
    {
        using var baseStream = CreateStream();

        Assert.Throws<ArgumentException>(() =>
            new RangeStream(baseStream, fromPosition: 0, maxLength: 0));
    }

    [TestMethod]
    public void Constructor_Throws_WhenStreamIsNull()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new RangeStream(null!, fromPosition: 0, maxLength: 10));
    }

    [TestMethod]
    public void Write_ThrowsNotSupportedException()
    {
        using var baseStream = CreateStream();
        var range = new RangeStream(baseStream, fromPosition: 0, maxLength: 10);

        Assert.Throws<NotSupportedException>(() =>
            range.Write(new byte[1], 0, 1));
    }

    [TestMethod]
    public void CanWrite_IsAlwaysFalse()
    {
        using var baseStream = CreateStream();
        var range = new RangeStream(baseStream, fromPosition: 0, maxLength: 10);

        Assert.IsFalse(range.CanWrite);
    }
}
