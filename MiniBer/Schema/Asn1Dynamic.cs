/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Numerics;

namespace MiniBer.Schema
{
    /// <summary>
    /// A decoded SEQUENCE, SET or CHOICE value whose components are read as members, with the C#
    /// dynamic keyword: order.customer, order.items[0].quantity. Made by Asn1Element.AsDynamic().
    /// </summary>
    /// <remarks>
    /// <para>
    /// A member is a component, by its ASN.1 name. Names that are not C# identifiers can be written
    /// with an underscore for the hyphen, or as the generated classes spell them: msg-type is
    /// msg_type, msgType or MsgType. A name that is not a component of the type throws
    /// RuntimeBinderException; an absent OPTIONAL component, and an alternative of a CHOICE that was
    /// not chosen, are null.
    /// </para>
    /// <para>
    /// Members give plain values: see Asn1Element.AsDynamic(). Element and Choice are the only members
    /// of this class itself; ASN.1 names start with a lower-case letter, so they don't hide components.
    /// </para>
    /// <para>
    /// Optional by nature: nothing else in the library uses it, and it can't be used in applications
    /// published with Native AOT, where the dynamic keyword doesn't work.
    /// </para>
    /// </remarks>
#if NET7_0_OR_GREATER
    [RequiresDynamicCode(Asn1Dynamic.NotForAot)]
#endif
#if NET5_0_OR_GREATER
    [RequiresUnreferencedCode(Asn1Dynamic.NotForTrimming)]
#endif
    public sealed class Asn1Dynamic : DynamicObject
    {
        internal const string NotForAot = "The dynamic keyword is not supported with Native AOT: use Asn1Element or generated classes.";
        internal const string NotForTrimming = "The dynamic keyword is not safe with trimming: use Asn1Element or generated classes.";

        internal Asn1Dynamic(Asn1Element element)
        {
            Element = element;
        }

        /// <summary>
        /// The element behind this object: for everything the members don't give (the node, the type,
        /// IsDefault, UnknownExtensions), and to encode the value again.
        /// </summary>
        public Asn1Element Element { get; }

        /// <summary>
        /// For a CHOICE, the name of the chosen alternative (null if it is unknown to the schema);
        /// null for a SEQUENCE or SET.
        /// </summary>
        public string? Choice => Element.Kind == Asn1TypeKind.Choice ? Element.Choice : null;

        /// <summary>
        /// The names of the components (SEQUENCE, SET) or of the alternatives (CHOICE).
        /// </summary>
        public override IEnumerable<string> GetDynamicMemberNames() =>
            Element.Definition?.Components.Select(c => c.Name).Where(n => n.Length > 0) ?? [];

        public override bool TryGetMember(GetMemberBinder binder, out object? result)
        {
            result = null;
            if (binder == null)
            {
                return false;
            }
            var name = ComponentName(binder.Name);
            if (name == null)
            {
                return false; // not a component of the type: RuntimeBinderException
            }
            if (Element.Kind == Asn1TypeKind.Choice)
            {
                result = Element.Choice == name && Element.Chosen != null ? ValueOf(Element.Chosen) : null;
            }
            else
            {
                result = Element.Fields.FirstOrDefault(f => f.Name == name) is Asn1Element field ? ValueOf(field) : null;
            }
            return true;
        }

        /// <summary>
        /// The value in a notation close to ASN.1, as Asn1Element.ToString().
        /// </summary>
        public override string ToString() => Element.ToString();

        /// <summary>
        /// The ASN.1 name a member name stands for: itself, or the component whose name is the same
        /// without hyphens, underscores and case.
        /// </summary>
        private string? ComponentName(string member)
        {
            var components = Element.Definition?.Components;
            if (components == null)
            {
                return null;
            }
            foreach (var c in components)
            {
                if (c.Name == member) return c.Name;
            }
            var wanted = Fold(member);
            string? found = null;
            foreach (var c in components)
            {
                if (c.Name.Length > 0 && Fold(c.Name) == wanted)
                {
                    if (found != null) return null; // two components spelled alike: use the exact name
                    found = c.Name;
                }
            }
            return found;
        }

        private static string Fold(string name) =>
            name.Replace("-", "").Replace("_", "").ToUpperInvariant();

        /// <summary>
        /// The value of an element for dynamic code.
        /// </summary>
        internal static object? ValueOf(Asn1Element element)
        {
            switch (element.Kind)
            {
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                    return new Asn1Dynamic(element);
                case Asn1TypeKind.Choice:
                    // An alternative of a later version, unknown to the schema: its node.
                    return element.Choice == null ? element.Chosen?.Value : new Asn1Dynamic(element);
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                    return element.Items.Select(ValueOf).ToList();
                case Asn1TypeKind.Integer:
                    return element.Value is BigInteger number ? Smallest(number) : null;
                case Asn1TypeKind.Enumerated:
                    // The name of the item; the number for an item of a later version.
                    return element.NamedValue ?? (element.Value is BigInteger item ? Smallest(item) : null);
                case Asn1TypeKind.Null:
                    return Asn1Null.Value;
                case Asn1TypeKind.Real:
                    return element.Real;
                case Asn1TypeKind.BitString when element.Definition?.NamedNumbers.Count > 0:
                    return element.NamedBits.ToList();
                case Asn1TypeKind.Any or Asn1TypeKind.OpenType when element.DefinedValue != null:
                    return ValueOf(element.DefinedValue);
                default:
                    return element.Value;
            }
        }

        /// <summary>
        /// An INTEGER as int when it fits, else long, else BigInteger: whatever the variable it is
        /// assigned to (int, long, BigInteger), the assignment works when the value fits.
        /// </summary>
        // CA1859 asks for BigInteger as the return type: the three types returned are the point.
#pragma warning disable CA1859
        private static object Smallest(BigInteger value)
#pragma warning restore CA1859
        {
            // Not a conditional expression: its branches would all be converted to BigInteger.
            if (value >= int.MinValue && value <= int.MaxValue)
            {
                return (int)value;
            }
            if (value >= long.MinValue && value <= long.MaxValue)
            {
                return (long)value;
            }
            return value;
        }
    }
}
