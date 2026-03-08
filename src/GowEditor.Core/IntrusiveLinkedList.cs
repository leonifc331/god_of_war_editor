namespace GowEditor.Core;

public class IntrusiveListNode<TNode>
    where TNode : IntrusiveListNode<TNode>
{
    internal TNode? _prev;
    internal TNode? _next;

    public TNode? Prev => _prev;
    public TNode? Next => _next;
}

public class IntrusiveLinkedList<TNode>
    where TNode : IntrusiveListNode<TNode>
{
    private TNode? _head;
    private TNode? _tail;
    private int _count;

    public int Count => _count;
    public bool IsEmpty => _count == 0;

    public void AddFirst(TNode node)
    {
        node._prev = null;
        node._next = _head;

        if (_head != null)
            _head._prev = node;
        else
            _tail = node;

        _head = node;
        _count++;
    }

    public void AddLast(TNode node)
    {
        node._prev = _tail;
        node._next = null;

        if (_tail != null)
            _tail._next = node;
        else
            _head = node;

        _tail = node;
        _count++;
    }

    public void InsertBefore(TNode before, TNode node)
    {
        node._prev = before._prev;
        node._next = before;

        if (before._prev != null)
            before._prev._next = node;
        else
            _head = node;

        before._prev = node;
        _count++;
    }

    public void InsertAfter(TNode after, TNode node)
    {
        node._prev = after;
        node._next = after._next;

        if (after._next != null)
            after._next._prev = node;
        else
            _tail = node;

        after._next = node;
        _count++;
    }

    public void Remove(TNode node)
    {
        if (node._prev != null)
            node._prev._next = node._next;
        else
            _head = node._next;

        if (node._next != null)
            node._next._prev = node._prev;
        else
            _tail = node._prev;

        node._prev = null;
        node._next = null;
        _count--;
    }

    public void Clear()
    {
        var node = _head;
        while (node != null)
        {
            var next = node._next;
            node._prev = null;
            node._next = null;
            node = next;
        }
        _head = null;
        _tail = null;
        _count = 0;
    }

    public IEnumerable<TNode> Enumerate()
    {
        var node = _head;
        while (node != null)
        {
            yield return node;
            node = node._next;
        }
    }

    public IEnumerable<TNode> EnumerateReverse()
    {
        var node = _tail;
        while (node != null)
        {
            yield return node;
            node = node._prev;
        }
    }
}
