using GowEditor.Core;
using Xunit;

namespace GowEditor.Tests;

file class TestNode : IntrusiveListNode<TestNode>
{
    public int Value { get; set; }

    public TestNode(int value) => Value = value;
}

public class IntrusiveLinkedListTest
{
    [Fact]
    public void AddFirst_OrderIsReversed()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddFirst(n1);
        list.AddFirst(n2);
        list.AddFirst(n3);

        Assert.Equal(3, list.Count);
        Assert.Equal([3, 2, 1], list.Enumerate().Select(n => n.Value).ToArray());
    }

    [Fact]
    public void AddLast_OrderIsPreserved()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddLast(n1);
        list.AddLast(n2);
        list.AddLast(n3);

        Assert.Equal(3, list.Count);
        Assert.Equal([1, 2, 3], list.Enumerate().Select(n => n.Value).ToArray());
    }

    [Fact]
    public void Remove_UpdatesLinks()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddLast(n1);
        list.AddLast(n2);
        list.AddLast(n3);

        list.Remove(n2);
        Assert.Equal(2, list.Count);
        Assert.Same(n3, n1.Next);
        Assert.Same(n1, n3.Prev);
        Assert.Null(n2.Prev);
        Assert.Null(n2.Next);

        list.Remove(n1);
        Assert.Equal(1, list.Count);

        list.Remove(n3);
        Assert.Equal(0, list.Count);
        Assert.True(list.IsEmpty);
    }

    [Fact]
    public void InsertBefore_CorrectPosition()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddLast(n1);
        list.AddLast(n3);
        list.InsertBefore(n3, n2);

        Assert.Equal(3, list.Count);
        Assert.Equal([1, 2, 3], list.Enumerate().Select(n => n.Value).ToArray());

        var n0 = new TestNode(0);
        list.InsertBefore(n1, n0);

        Assert.Equal(4, list.Count);
        Assert.Equal([0, 1, 2, 3], list.Enumerate().Select(n => n.Value).ToArray());
    }

    [Fact]
    public void InsertAfter_CorrectPosition()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddLast(n1);
        list.AddLast(n3);
        list.InsertAfter(n1, n2);

        Assert.Equal(3, list.Count);
        Assert.Equal([1, 2, 3], list.Enumerate().Select(n => n.Value).ToArray());

        var n4 = new TestNode(4);
        list.InsertAfter(n3, n4);

        Assert.Equal(4, list.Count);
        Assert.Equal([1, 2, 3, 4], list.Enumerate().Select(n => n.Value).ToArray());
    }

    [Fact]
    public void Clear_EmptiesList()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddLast(n1);
        list.AddLast(n2);
        list.AddLast(n3);

        list.Clear();

        Assert.Equal(0, list.Count);
        Assert.Null(n1.Next); Assert.Null(n1.Prev);
        Assert.Null(n2.Next); Assert.Null(n2.Prev);
        Assert.Null(n3.Next); Assert.Null(n3.Prev);
    }

    [Fact]
    public void Enumerate_ForwardAndReverse()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        var n2 = new TestNode(2);
        var n3 = new TestNode(3);

        list.AddLast(n1);
        list.AddLast(n2);
        list.AddLast(n3);

        Assert.Equal([1, 2, 3], list.Enumerate().Select(n => n.Value).ToArray());
        Assert.Equal([3, 2, 1], list.EnumerateReverse().Select(n => n.Value).ToArray());
    }

    [Fact]
    public void SingleElement_RemoveProducesEmptyList()
    {
        var list = new IntrusiveLinkedList<TestNode>();
        var n1 = new TestNode(1);
        list.AddLast(n1);

        Assert.Equal(1, list.Count);
        Assert.Null(n1.Prev);
        Assert.Null(n1.Next);

        list.Remove(n1);
        Assert.True(list.IsEmpty);
    }
}
