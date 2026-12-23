namespace ApiShape.Internal;

/// <summary>A field expression parsed into a tree of <see cref="SelectionScope"/>s.</summary>
internal sealed class ParsedFieldSelection
{
    /// <summary>Separates the field list from a mode suffix, as in <c>Name,Email|i</c>.</summary>
    public const char SuffixSeparator = '|';

    public SelectionScope Root { get; }

    public ParsedFieldSelection(string expression, FieldSelectorOptions options)
    {
        var fieldText = expression.AsSpan();
        var exclude = false;
        var suffixSeparatorIndex = expression.IndexOf(SuffixSeparator);
        if (suffixSeparatorIndex >= 0)
        {
            var suffix = fieldText[(suffixSeparatorIndex + 1)..];
            if (!suffix.Equals("i", StringComparison.OrdinalIgnoreCase))
                throw new FormatException($"Invalid field expression: unknown suffix '{SuffixSeparator}{suffix.ToString()}'. Use '{SuffixSeparator}i' to exclude the listed fields.");
            exclude = true;
            fieldText = fieldText[..suffixSeparatorIndex];
        }

        Root = Parse(fieldText, exclude, options);
        MergeRepeatedFields(Root);
    }

    private static SelectionScope Parse(ReadOnlySpan<char> fieldText, bool exclude, FieldSelectorOptions options)
    {
        var root = new SelectionScope(exclude);
        Stack<(SelectionScope Scope, FieldSelectionNode? Owner)> openScopes = new();
        openScopes.Push((root, null));
        FieldSelectionNode? lastField = null; // the field a following start delimiter would open

        var position = 0;
        while (position < fieldText.Length)
        {
            var character = fieldText[position];
            if (character == options.NestedFieldStartDelimiter)
            {
                if (lastField is null)
                    throw InvalidExpression($"'{character}' must follow a field name", position);

                var scope = new SelectionScope(exclude);
                lastField.Children = scope;
                openScopes.Push((scope, lastField));
                lastField = null;
                position++;
                continue;
            }

            if (character == options.NestedFieldEndDelimiter)
            {
                if (openScopes.Count == 1)
                    throw InvalidExpression($"'{character}' has no matching '{options.NestedFieldStartDelimiter}'", position);

                var (closed, owner) = openScopes.Pop();
                if (closed.Fields.Count == 0)
                    owner!.Children = null; // "Address[]" selects the field as a whole
                lastField = null;
                position++;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                position++;
                continue;
            }

            if (character == options.FieldSeparator)
            {
                lastField = null;
                position++;
                continue;
            }

            var fieldStart = position;
            while (position < fieldText.Length && !IsFieldDelimiter(fieldText[position], options))
                position++;

            lastField = new FieldSelectionNode(fieldText[fieldStart..position].TrimEnd().ToString());
            openScopes.Peek().Scope.Add(lastField);
        }

        if (openScopes.Count > 1)
            throw InvalidExpression($"'{options.NestedFieldStartDelimiter}' is not closed", fieldText.Length);

        return root;
    }

    /// <summary>
    /// Leaves each field once per level, where it was first named: "a[x],a[y]" becomes "a[x,y]", and "a" together with
    /// "a[x]" is the whole of "a". Runs before the tree is shared, with an explicit stack since nesting is up to the caller.
    /// </summary>
    private static void MergeRepeatedFields(SelectionScope root)
    {
        Stack<SelectionScope> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var scope = pending.Pop();
            scope.MergeRepeatedFields();
            foreach (var field in scope.Fields)
            {
                if (field.Children is { } children)
                    pending.Push(children);
            }
        }
    }

    private static FormatException InvalidExpression(string reason, int position)
        => new($"Invalid field expression: {reason} (position {position}).");

    private static bool IsFieldDelimiter(char character, FieldSelectorOptions options)
        => character == options.FieldSeparator || character == options.NestedFieldStartDelimiter
            || character == options.NestedFieldEndDelimiter;
}
