/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Tag } from "../tag.js";
import { UniversalTypes, enumName } from "../types.js";
import type { Node } from "../node.js";
import type { Asn1Token } from "./lexer.js";

// What ASN.1 modules are made of: modules, types, values, and the information object classes,
// objects and object sets of X.681.

/** The tagging environment of a module (X.680 13.1). */
export enum Asn1TagDefault {
    Explicit,
    Implicit,
    Automatic,
}

/** How a tag is applied (X.680 31.2). */
export enum Asn1TagMode {
    /** The tag wraps the encoding of the inner type ([n] EXPLICIT). */
    Explicit,
    /** The tag replaces the tag of the inner type ([n] IMPLICIT). */
    Implicit,
}

/** The kind of an ASN.1 type. */
export enum Asn1TypeKind {
    Boolean,
    Integer,
    Enumerated,
    Real,
    Null,
    BitString,
    OctetString,
    ObjectIdentifier,
    RelativeOid,
    /** A restricted character string: universalType says which one. */
    CharacterString,
    /** UTCTime, GeneralizedTime and the X.680 time types: universalType says which one. */
    Time,
    Sequence,
    Set,
    SequenceOf,
    SetOf,
    Choice,
    /** ANY or ANY DEFINED BY (1988 syntax). */
    Any,
    /**
     * A type MiniBer can't describe (information object class fields, parameterized references,
     * INSTANCE OF): its values are kept as plain nodes.
     */
    OpenType,
    /** EXTERNAL, EMBEDDED PDV, CHARACTER STRING. */
    Other,
    /** A reference to a type defined elsewhere: see referenceName and resolve(). */
    Reference,
}

/** The kind of an ASN.1 value in module text. */
export enum Asn1ValueKind {
    Integer,
    Boolean,
    Null,
    /** "text" */
    String,
    /** '0101'B */
    BinaryString,
    /** '0AFF'H */
    HexString,
    /** A name: a value reference, a named number, an enumeration item; number is set for name(number). */
    Identifier,
    /** { ... }: OBJECT IDENTIFIER, SEQUENCE, SET, BIT STRING named bits... elements has the contents. */
    Braces,
    /** name : value, a CHOICE value. */
    Choice,
    /** MIN, MAX, PLUS-INFINITY, MINUS-INFINITY. */
    Special,
    /** A real number with a fraction or an exponent: 3.14, 1.5E3. */
    Real,
}

/** A name and number: INTEGER named numbers, ENUMERATED items, BIT STRING named bits. */
export class Asn1NamedNumber {
    readonly name: string;

    /** The number, once resolved (ENUMERATED items without a number are numbered automatically). */
    number = 0n;

    /** The value as written (a number, or a value reference), null if not written. */
    readonly value: Asn1Value | null;

    /** True for ENUMERATED items after the extension marker. */
    readonly isExtensionAddition: boolean;

    /** @internal */
    constructor(name: string, value: Asn1Value | null, isExtension: boolean) {
        this.name = name;
        this.value = value;
        this.isExtensionAddition = isExtension;
    }

    toString(): string {
        return `${this.name}(${this.number})`;
    }
}

/**
 * @internal The types whose DEFAULT is given as a node, built from the value written in the module, and
 * as the element decoded from it: a REAL, and what has other values inside.
 */
export function isStructuredDefault(definition: Asn1Type | null): boolean {
    const kind = definition?.kind;
    return kind === Asn1TypeKind.Real || kind === Asn1TypeKind.Sequence || kind === Asn1TypeKind.Set ||
        kind === Asn1TypeKind.SequenceOf || kind === Asn1TypeKind.SetOf || kind === Asn1TypeKind.Choice;
}

/** A component of a SEQUENCE or SET, or an alternative of a CHOICE. */
export class Asn1Component {
    readonly name: string;
    type: Asn1Type;

    /** OPTIONAL. */
    readonly isOptional: boolean;

    /** DEFAULT value, or null. */
    readonly defaultValue: Asn1Value | null;

    /** True for components after the extension marker "...". */
    readonly isExtensionAddition: boolean;

    readonly line: number;
    readonly column: number;

    /** For COMPONENTS OF: the type whose components are included (replaced by them during resolution). @internal */
    componentsOf: Asn1Type | null = null;

    /** @internal The DEFAULT value as a node, for the values that are given as one: built once (null: none). */
    defaultNode: Node | null | undefined = undefined;

    /** @internal */
    constructor(name: string, type: Asn1Type, optional: boolean, defaultValue: Asn1Value | null, isExtension: boolean,
        line: number, column: number) {
        this.name = name;
        this.type = type;
        this.isOptional = optional;
        this.defaultValue = defaultValue;
        this.isExtensionAddition = isExtension;
        this.line = line;
        this.column = column;
    }

    /** True if the component can be absent: OPTIONAL, DEFAULT, or an extension addition. */
    get canBeAbsent(): boolean {
        return this.isOptional || this.defaultValue !== null || this.isExtensionAddition;
    }

    /** @internal */
    with(type: Asn1Type, isExtension: boolean): Asn1Component {
        return new Asn1Component(this.name, type, this.isOptional, this.defaultValue, isExtension, this.line, this.column);
    }

    toString(): string {
        let text = `${this.name} ${this.type}`;
        if (this.isOptional) text += " OPTIONAL";
        if (this.defaultValue !== null) text += ` DEFAULT ${this.defaultValue}`;
        return text;
    }
}

/** A value written in module text: DEFAULT values and value assignments. */
export class Asn1Value {
    readonly kind: Asn1ValueKind;

    /**
     * The value as written: the number, the name, the string without quotes, the digits of a binary
     * or hexadecimal string.
     */
    readonly text: string;

    /** The integer value: of a number, of name(number), or of a value reference to an INTEGER once resolved. */
    number: bigint | null = null;

    /** For name(number) in braces: the number as written. @internal */
    writtenNumber: bigint | null = null;

    /** The dotted OBJECT IDENTIFIER (or RELATIVE-OID), once resolved. */
    objectIdentifier: string | null = null;

    /** For Braces: the values inside, in order (commas are not kept). For Choice: the chosen value. */
    elements: readonly Asn1Value[] = [];

    /** @internal For a name inside a DEFAULT value: the value assignment it refers to, if it is one. */
    referenced: Asn1ValueAssignment | null = null;

    // name{...}: a parameterized value. Where the "{" is among the tokens of the module, and what
    // was given for the parameters of the type the value is written in.
    /** @internal */ argumentsStart = -1;
    /** @internal */ environment: Map<string, Asn1Argument> | null = null;

    // { ... }: where the "{" is among the tokens of the module. After a name inside other braces,
    // it is what is given for the parameters of a parameterized value: { 1 2 arc{3} }.
    /** @internal */ bracesStart = -1;

    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(kind: Asn1ValueKind, text: string, line: number, column: number) {
        this.kind = kind;
        this.text = text;
        this.line = line;
        this.column = column;
    }

    toString(): string {
        switch (this.kind) {
            case Asn1ValueKind.String: return `"${this.text}"`;
            case Asn1ValueKind.BinaryString: return `'${this.text}'B`;
            case Asn1ValueKind.HexString: return `'${this.text}'H`;
            case Asn1ValueKind.Braces: return "{ " + this.elements.join(" ") + " }";
            case Asn1ValueKind.Choice: return `${this.text} : ${this.elements[0]}`;
            default:
                return this.kind === Asn1ValueKind.Identifier && this.writtenNumber !== null
                    ? `${this.text}(${this.writtenNumber})`
                    : this.text;
        }
    }
}

/** A value assignment: name Type ::= value. */
export class Asn1ValueAssignment {
    readonly name: string;
    readonly type: Asn1Type;
    readonly value: Asn1Value;
    readonly module: Asn1Module;

    // Where the "{" of the value is among the tokens of the module, if the value is in braces and
    // its type is a plain reference: it may turn out to be an information object. -1 otherwise.
    /** @internal */ bodyStart = -1;

    /** @internal */
    constructor(name: string, type: Asn1Type, value: Asn1Value, module: Asn1Module) {
        this.name = name;
        this.type = type;
        this.value = value;
        this.module = module;
    }

    toString(): string {
        return `${this.name} ${this.type} ::= ${this.value}`;
    }
}

/**
 * "@component" in a table constraint (X.682 10.7): the component that identifies the object.
 * @internal
 */
export class Asn1AtReference {
    constructor(
        /**
         * The dots after "@": 1 for a component of the innermost SEQUENCE or SET the constraint is
         * written in, one more for each level out; 0 for a path from the outermost.
         */
        readonly levels: number,
        /** The component, and the components inside it. */
        readonly path: string[]) {
    }

    toString(): string {
        return this.path.join(".");
    }
}

/** @internal */
export enum Asn1ParameterKind {
    Type,
    Value,
    Object,
    ObjectSet,
    Class,
    ValueSet,
    Unsupported,
}

/**
 * A parameter of a parameterized type (X.683 8): "Name", or "Governor : name".
 * @internal
 */
export class Asn1Parameter {
    constructor(
        readonly name: string,
        readonly hasGovernor: boolean,
        /** The governor, when it is a reference: a type or a class. Null for other types (INTEGER...). */
        readonly governor: string | null,
        readonly governorModule: string | null) {
    }
}

/**
 * "Name { parameters } ::= Type", kept as it is: the type is read each time it is used, with what
 * is given for the parameters.
 * @internal
 */
export class Asn1ParameterizedType {
    // For a parameterized object or object set, "name { parameters } CLASS ::= { ... }": the class
    // as written (it can be one of the parameters), and whether it is a set.
    governor: string | null = null;
    governorModule: string | null = null;
    isSet = false;

    // Name { parameters } Type ::= { values }: a parameterized set of values of a type. The body
    // starts at the type.
    isValueSet = false;
    line = 0;
    column = 0;

    constructor(
        readonly name: string,
        readonly module: Asn1Module,
        readonly parameters: Asn1Parameter[],
        readonly bodyStart: number) {
    }
}

/**
 * What is given for a parameter where a parameterized type is used.
 * @internal
 */
export class Asn1Argument {
    type: Asn1Type | null = null;
    value: Asn1Value | null = null;
    object: Asn1Object | null = null;
    objectSet: Asn1ObjectSet | null = null;

    // For a parameter that stands for a class: AlgorithmIdentifier{SIGNATURE-ALGORITHM, {...}}.
    class: Asn1Class | null = null;

    // An object given by name, until it is found.
    reference: string | null = null;

    // As written, with the parameters of the type it is written in replaced.
    text = "";
}

/**
 * "Name GOVERNOR ::= { ... }", kept until the modules are resolved: an object set if the governor
 * is a class.
 * @internal
 */
export class Asn1PendingSet {
    // Name CLASS{...} ::= { ... }: where the "{" of what is given for the parameters of the class is.
    governorArguments = -1;

    constructor(
        readonly name: string,
        readonly governor: string,
        readonly governorModule: string | null,
        readonly bodyStart: number,
        readonly line: number,
        readonly column: number) {
    }

    // Where the governor is among the tokens: one name, or Module.Name, then "::=" and the "{".
    get governorStart(): number {
        return this.governorArguments >= 0
            ? this.governorArguments - 1
            : this.bodyStart - (this.governorModule !== null ? 4 : 2);
    }
}

/**
 * A module named in IMPORTS, with the position of its name.
 * @internal
 */
export class ImportedModule {
    // The identifier written after the name: FROM Name { iso(1) ... }.
    identifier: Asn1Value | null = null;

    constructor(
        // The name as written; the name of the module with the same identifier, if no module has that name.
        public module: string,
        readonly line: number,
        readonly column: number) {
    }
}

/** An ASN.1 module: its type and value assignments. */
export class Asn1Module {
    readonly name: string;

    /** The module identifier (DefinitiveIdentification), dotted, if given and resolvable. */
    objectIdentifier: string | null = null;

    tagDefault: Asn1TagDefault = Asn1TagDefault.Explicit;

    /** EXTENSIBILITY IMPLIED: every SEQUENCE, SET, CHOICE and ENUMERATED is extensible. */
    extensibilityImplied = false;

    /** Type assignments, by name, in text order. */
    readonly types = new Map<string, Asn1Type>();

    /** Value assignments, by name. */
    readonly values = new Map<string, Asn1ValueAssignment>();

    /** Imported symbols, with the name of the module they come from. */
    readonly imports = new Map<string, string>();

    /** Information object classes (X.681), by name. */
    readonly classes = new Map<string, Asn1Class>();

    /** Information objects (X.681), by name. */
    readonly objects = new Map<string, Asn1Object>();

    /** Information object sets (X.681), by name. */
    readonly objectSets = new Map<string, Asn1ObjectSet>();

    readonly line: number;
    readonly column: number;

    /** The module identifier as written, resolved into objectIdentifier. @internal */
    headerOid: Asn1Value | null = null;

    // Until the modules are resolved: objects and object sets are read then, when their classes
    // are known, from the tokens of the module.
    /** @internal */ readonly pendingSets: Asn1PendingSet[] = [];
    // Their names: asked for every assignment of the module.
    /** @internal */ readonly pendingSetNames = new Set<string>();
    /** @internal */ readonly parameterized = new Map<string, Asn1ParameterizedType>();
    /** @internal */ readonly parameterizedObjects = new Map<string, Asn1ParameterizedType>();
    /** @internal */ readonly parameterizedValues = new Map<string, Asn1ParameterizedType>();
    /** @internal */ readonly parameterizedClasses = new Map<string, Asn1ParameterizedType>();
    /** @internal */ tokens: Asn1Token[] | null = null;

    /**
     * Names of skipped assignments (classes, object sets, parameterized assignments, MACROs):
     * references to them become open types instead of errors.
     * @internal
     */
    readonly unsupportedNames = new Set<string>();

    /** @internal */ readonly importedModules: ImportedModule[] = [];

    /** @internal */
    constructor(name: string, line: number, column: number) {
        this.name = name;
        this.line = line;
        this.column = column;
    }

    toString(): string {
        return this.name;
    }
}

/**
 * An ASN.1 type, as written in a module.
 *
 * tag and tagMode describe the tag written on this type (after automatic tagging). A Reference
 * keeps its own tag; resolve() gives the referenced definition. Use Asn1Schema to get types.
 */
export class Asn1Type {
    kind: Asn1TypeKind;

    /** The module where the type is written. */
    readonly module: Asn1Module;

    /** The name, for types defined by a type assignment (Name ::= ...); null for inner types. */
    name: string | null = null;

    /**
     * The universal type, for built-in types (e.g. Utf8String for a CharacterString, UtcTime for a
     * Time, Sequence for a SEQUENCE). Null for CHOICE, ANY, open types and references.
     */
    universalType: UniversalTypes | null = null;

    /** The tag written on this type ([APPLICATION 1], [0]...), or null. */
    tag: Tag | null = null;

    /**
     * The mode of tag, as resolved from the text (IMPLICIT/EXPLICIT) and the module's tag default.
     * Null if the type has no tag.
     */
    tagMode: Asn1TagMode | null = null;

    /** The mode written in the text, if any. @internal */
    writtenTagMode: Asn1TagMode | null = null;

    /** Components of a SEQUENCE or SET, alternatives of a CHOICE (COMPONENTS OF already expanded). */
    components: readonly Asn1Component[] = [];

    /** True if SEQUENCE, SET, CHOICE or ENUMERATED has the extension marker "...". */
    isExtensible = false;

    /** The element type of SEQUENCE OF and SET OF. */
    elementType: Asn1Type | null = null;

    /** The element name of SEQUENCE OF and SET OF, if written (SEQUENCE OF name Type). */
    elementName: string | null = null;

    /** Named numbers of INTEGER, items of ENUMERATED, named bits of BIT STRING. */
    namedNumbers: readonly Asn1NamedNumber[] = [];

    /** For ANY DEFINED BY: the name of the component that identifies the type. */
    definedBy: string | null = null;

    /** For references: the name of the referenced type. */
    referenceName: string | null = null;

    // Name{...}: where the "{" is among the tokens of the module; -1 for a plain reference.
    /** @internal */ argumentsStart = -1;

    // CLASS{...}.&field: where the "{" is, for a field of a parameterized class.
    /** @internal */ classArgumentsStart = -1;

    // identifier < Type, a selection type (X.680 30): the alternative, and the CHOICE as written.
    /** @internal */ selection: string | null = null;
    /** @internal */ selectionOf: Asn1Type | null = null;

    /**
     * For a type written as a field of an information object class: the field. EXTENSION.&id is a
     * reference to the type of the field; EXTENSION.&ExtnType is an open type.
     */
    classField: Asn1ClassField | null = null;

    /**
     * The object set of a table constraint (X.682 10), e.g. CertExtensions for
     * EXTENSION.&ExtnType({CertExtensions}{@extnID}): the value is of an object of the set, the one
     * definedBy says.
     */
    objectSet: Asn1ObjectSet | null = null;

    /**
     * The type of a contents constraint (X.682 11): for OCTET STRING (CONTAINING Type) and
     * BIT STRING (CONTAINING Type), the type of the value encoded in the string.
     */
    contained: Asn1Type | null = null;

    // CLASS.&field as written, until the modules are resolved.
    /** @internal */ classReference: string | null = null;
    /** @internal */ classModule: string | null = null;
    /** @internal */ classFieldPath: string | null = null;

    // The class of an INSTANCE OF, on the two components it stands for.
    /** @internal */ instanceOf: string | null = null;

    // ({ObjectSet}...): where the "{" is among the tokens of the module.
    /** @internal */ tableStart = -1;

    // ({ObjectSet}{@a, @.b}): the components that say which object of the set the value is of.
    /** @internal */ atComponents: Asn1AtReference[] | null = null;

    // For a type read as part of a parameterized type: what was given for the parameters.
    /** @internal */ environment: Map<string, Asn1Argument> | null = null;

    // For a parameterized type read for one of its uses: the names of what was given for its
    // parameters, when each has one (a type, a value, an object or an object set by name).
    /** @internal */ argumentNames: string[] | null = null;

    /** For references written as Module.Type: the module name. */
    referenceModule: string | null = null;

    /**
     * For references, after resolution: the referenced type. Null if it comes from a module that
     * was not given (see Asn1Schema.diagnostics).
     */
    target: Asn1Type | null = null;

    /** The constraint text, if any (e.g. "SIZE (1..MAX)"), not interpreted. */
    constraint: string | null = null;

    /**
     * True when constraint is a single value range, "(lower..upper)", whose bounds could be resolved
     * (numbers, MIN, MAX, INTEGER value references) and that is not extensible.
     * @internal
     */
    hasValueRange = false;

    /**
     * Used by the decoder: the tags a value of this type can start with, once computed (a set of
     * tags, or a marker for "any tag").
     * @internal
     */
    firstTagsCache: unknown = null;

    /** Used by the decoder: constraint, parsed, once it was needed. @internal */
    constraintCache: unknown = null;

    /** Bounds of the value range; null for MIN and MAX. @internal */
    rangeMinimum: bigint | null = null;
    /** @internal */ rangeMaximum: bigint | null = null;

    readonly line: number;
    readonly column: number;

    /** @internal */ readonly parsedComponents: Asn1Component[] = [];

    /** @internal */
    constructor(kind: Asn1TypeKind, module: Asn1Module, line: number, column: number) {
        this.kind = kind;
        this.module = module;
        this.line = line;
        this.column = column;
    }

    /**
     * The definition behind references: follows target until a type that is not a reference.
     * Returns null if a reference can't be resolved (import from a module not given). Tags of the
     * references followed are not part of the result: see tag on each type.
     */
    resolve(): Asn1Type | null {
        let t: Asn1Type | null = this;
        for (let guard = 0; t !== null && t.kind === Asn1TypeKind.Reference; guard++) {
            if (guard > 1000) return null;
            t = t.target;
        }
        return t;
    }

    /** A copy that shares what this type refers to. @internal */
    clone(): Asn1Type {
        const copy = Object.create(Asn1Type.prototype) as Asn1Type;
        return Object.assign(copy, this);
    }

    toString(): string {
        let text = "";
        if (this.tag !== null) {
            text += `${this.tag} `;
            if (this.tagMode !== null) text += this.tagMode === Asn1TagMode.Explicit ? "EXPLICIT " : "IMPLICIT ";
        }
        switch (this.kind) {
            case Asn1TypeKind.Reference:
                text += this.referenceModule !== null ? `${this.referenceModule}.${this.referenceName}` : (this.referenceName ?? "");
                break;
            case Asn1TypeKind.Sequence:
            case Asn1TypeKind.Set:
            case Asn1TypeKind.Choice:
                text += this.kind === Asn1TypeKind.Sequence ? "SEQUENCE" : this.kind === Asn1TypeKind.Set ? "SET" : "CHOICE";
                text += " { " + this.components.join(", ");
                if (this.isExtensible) text += this.components.length > 0 ? ", ..." : "...";
                text += " }";
                break;
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf:
                text += this.kind === Asn1TypeKind.SequenceOf ? "SEQUENCE OF " : "SET OF ";
                if (this.elementName !== null) text += `${this.elementName} `;
                text += this.elementType === null ? "" : this.elementType.toString();
                break;
            case Asn1TypeKind.Any:
                text += this.definedBy !== null ? `ANY DEFINED BY ${this.definedBy}` : "ANY";
                break;
            case Asn1TypeKind.OpenType:
                text += this.classField !== null ? `${this.classReference ?? ""}.${this.classFieldPath ?? ""}` : "open type";
                break;
            default:
                text += keywordFor(this.kind, this.universalType);
                if (this.namedNumbers.length > 0) {
                    text += " { " + this.namedNumbers.join(", ") + " }";
                }
                break;
        }
        return text;
    }
}

function keywordFor(kind: Asn1TypeKind, type: UniversalTypes | null): string {
    switch (kind) {
        case Asn1TypeKind.Boolean: return "BOOLEAN";
        case Asn1TypeKind.Integer: return "INTEGER";
        case Asn1TypeKind.Enumerated: return "ENUMERATED";
        case Asn1TypeKind.Real: return "REAL";
        case Asn1TypeKind.Null: return "NULL";
        case Asn1TypeKind.BitString: return "BIT STRING";
        case Asn1TypeKind.OctetString: return "OCTET STRING";
        case Asn1TypeKind.ObjectIdentifier: return "OBJECT IDENTIFIER";
        case Asn1TypeKind.RelativeOid: return "RELATIVE-OID";
        default: break;
    }
    switch (type) {
        case UniversalTypes.Utf8String: return "UTF8String";
        case UniversalTypes.IA5String: return "IA5String";
        case UniversalTypes.BmpString: return "BMPString";
        case UniversalTypes.UtcTime: return "UTCTime";
        case UniversalTypes.External: return "EXTERNAL";
        case UniversalTypes.EmbeddedPdv: return "EMBEDDED PDV";
        case UniversalTypes.CharacterString: return "CHARACTER STRING";
        case UniversalTypes.TimeOfDay: return "TIME-OF-DAY";
        case UniversalTypes.DateTime: return "DATE-TIME";
        case UniversalTypes.Date: return "DATE";
        case UniversalTypes.Duration: return "DURATION";
        case UniversalTypes.Time: return "TIME";
        case UniversalTypes.T61String: return "TeletexString";
        case UniversalTypes.ObjectDescriptor: return "ObjectDescriptor";
        case UniversalTypes.OidIri: return "OID-IRI";
        case UniversalTypes.RelativeOidIri: return "RELATIVE-OID-IRI";
        case null: return enumName(Asn1TypeKind, kind);
        default: return enumName(UniversalTypes, type);
    }
}

// ---------------------------------------------------------------
// Information object classes (X.681).
// ---------------------------------------------------------------

/** What a field of an information object class holds (X.681 9). */
export enum Asn1FieldKind {
    /** A type: &Type. */
    Type,
    /** A value of a given type: &id OBJECT IDENTIFIER. */
    FixedTypeValue,
    /** A value of the type held by another field: &value &Type. */
    VariableTypeValue,
    /** A set of values of a given type: &Values INTEGER. */
    ValueSet,
    /** A set of values of the type held by another field: &Values &Type. */
    VariableTypeValueSet,
    /** An object of a class: &algorithm ALGORITHM. */
    Object,
    /** A set of objects of a class: &Algorithms ALGORITHM. */
    ObjectSet,
}

/** A field of an information object class. */
export class Asn1ClassField {
    /** The name, without the ampersand: "id" for &id, "Type" for &Type. */
    readonly name: string;

    kind: Asn1FieldKind;

    /** The type of the values: for FixedTypeValue and ValueSet. */
    type: Asn1Type | null = null;

    /** The field that holds the type of the values, as written (e.g. "&Type"): for VariableTypeValue and VariableTypeValueSet. */
    typeField: string | null = null;

    /** The name of the class of the objects: for Object and ObjectSet. */
    className: string | null = null;

    /** The class of the objects; null if it is of a module that was not given. */
    class: Asn1Class | null = null;

    /** UNIQUE: no two objects of a set have the same value in this field, which so identifies them. */
    isUnique = false;

    isOptional = false;

    /** True if the field has a DEFAULT, of any kind. */
    hasDefault = false;

    /** The DEFAULT of a FixedTypeValue or VariableTypeValue field. */
    defaultValue: Asn1Value | null = null;

    /** The DEFAULT of a Type field. */
    defaultType: Asn1Type | null = null;

    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(name: string, kind: Asn1FieldKind, line: number, column: number) {
        this.name = name;
        this.kind = kind;
        this.line = line;
        this.column = column;
    }

    /** True if an object can leave the field out: OPTIONAL or with a DEFAULT. */
    get canBeAbsent(): boolean {
        return this.isOptional || this.hasDefault;
    }

    /** ASN.1 notation, e.g. "&id OBJECT IDENTIFIER UNIQUE". */
    toString(): string {
        let text = `&${this.name}`;
        if (this.type !== null) text += ` ${this.type}`;
        if (this.typeField !== null) text += ` ${this.typeField}`;
        if (this.className !== null) text += ` ${this.className}`;
        if (this.isUnique) text += " UNIQUE";
        if (this.isOptional) text += " OPTIONAL";
        if (this.defaultValue !== null) text += ` DEFAULT ${this.defaultValue}`;
        else if (this.defaultType !== null) text += ` DEFAULT ${this.defaultType}`;
        else if (this.hasDefault) text += " DEFAULT ...";
        return text;
    }
}

/**
 * An item of the WITH SYNTAX of a class (X.681 10): a word to write, a field to give, or a group of
 * items that can be left out.
 */
export class Asn1SyntaxItem {
    /** A word (or a comma) written as it is, e.g. "IDENTIFIED" or "BY"; null for a field or a group. */
    readonly literal: string | null;

    /** The name of a field, without the ampersand; null for a word or a group. */
    readonly field: string | null;

    /** The items of an optional group, written in brackets; null for a word or a field. */
    readonly group: readonly Asn1SyntaxItem[] | null;

    /** @internal */
    constructor(literal: string | null, field: string | null, group: readonly Asn1SyntaxItem[] | null) {
        this.literal = literal;
        this.field = field;
        this.group = group;
    }

    toString(): string {
        return this.literal ?? (this.field !== null ? "&" + this.field : "[" + this.group!.join(" ") + "]");
    }
}

function withoutAmpersand(name: string): string {
    if (typeof name !== "string") {
        throw new TypeError("The name of the field must be a string.");
    }
    return name.startsWith("&") ? name.substring(1) : name;
}

/**
 * An information object class (X.681): the definition of the rows of a table, each row being an
 * information object, e.g. the extensions of a certificate with their identifier and their type.
 */
export class Asn1Class {
    readonly name: string;

    /** The module the class is defined in. */
    readonly module: Asn1Module;

    /** The fields, in the order of the definition. */
    readonly fields: Asn1ClassField[];

    /**
     * The WITH SYNTAX of the class: how its objects are written. Null if it has none (objects are
     * then written as a list of fields: { &id value, &Type Type }).
     */
    readonly syntax: readonly Asn1SyntaxItem[] | null;

    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(name: string, module: Asn1Module, fields: Asn1ClassField[], syntax: readonly Asn1SyntaxItem[] | null,
        line: number, column: number) {
        this.name = name;
        this.module = module;
        this.fields = fields;
        this.syntax = syntax;
        this.line = line;
        this.column = column;
    }

    /** A field by name, with or without the ampersand; null if the class has no such field. */
    getField(name: string): Asn1ClassField | null {
        const plain = withoutAmpersand(name);
        return this.fields.find(f => f.name === plain) ?? null;
    }

    /** ASN.1 notation: CLASS { fields } [WITH SYNTAX { ... }]. */
    toString(): string {
        let text = "CLASS { " + this.fields.join(", ") + " }";
        if (this.syntax !== null) {
            text += " WITH SYNTAX { " + this.syntax.join(" ") + " }";
        }
        return text;
    }
}

/** What an information object gives for a field of its class (X.681 11). */
export class Asn1FieldSetting {
    /** The field of the class. */
    readonly field: Asn1ClassField;

    /** The type: for a Type field. */
    type: Asn1Type | null = null;

    /**
     * The value: for a FixedTypeValue or VariableTypeValue field (objectIdentifier and number are
     * resolved for OBJECT IDENTIFIER and INTEGER values). For a ValueSet or VariableTypeValueSet
     * field, the set as it is written, in braces, not interpreted.
     */
    value: Asn1Value | null = null;

    /** The object: for an Object field. */
    object: Asn1Object | null = null;

    /** The object set: for an ObjectSet field. */
    objectSet: Asn1ObjectSet | null = null;

    // A reference to an object or to an object set, until it is linked.
    /** @internal */ reference: string | null = null;

    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(field: Asn1ClassField, line: number, column: number) {
        this.field = field;
        this.line = line;
        this.column = column;
    }

    /** The name of the field, without the ampersand. */
    get name(): string {
        return this.field.name;
    }

    /** ASN.1 notation, e.g. "&id 2.5.29.15" or "&ExtnType KeyUsage". */
    toString(): string {
        const what =
            this.type !== null ? this.type.toString() :
            this.value !== null ? this.value.objectIdentifier ?? this.value.number?.toString() ?? this.value.toString() :
            this.object !== null ? this.object.name ?? this.object.toString() :
            this.objectSet !== null ? this.objectSet.name ?? this.objectSet.toString() :
            this.reference ?? "";
        return `&${this.name} ${what}`;
    }
}

/**
 * An information object (X.681 11): a row of the table its class describes, e.g. an extension of a
 * certificate with its identifier and the type of its value.
 */
export class Asn1Object {
    /** The name; null for an object written in place, inside an object set or another object. */
    readonly name: string | null;

    readonly class: Asn1Class;

    /** The module the object is defined in. */
    readonly module: Asn1Module;

    /**
     * The fields the object gives, in the order they are written. Fields left out (OPTIONAL, or with
     * a DEFAULT) are not there.
     */
    readonly settings: Asn1FieldSetting[] = [];

    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(name: string | null, objectClass: Asn1Class, module: Asn1Module, line: number, column: number) {
        this.name = name;
        this.class = objectClass;
        this.module = module;
        this.line = line;
        this.column = column;
    }

    /**
     * What the object gives for a field, by name, with or without the ampersand; null if the object
     * leaves the field out, or the class has no such field.
     */
    get(field: string): Asn1FieldSetting | null {
        const plain = withoutAmpersand(field);
        return this.settings.find(s => s.name === plain) ?? null;
    }

    /** The fields, in the notation every class has: { &id 2.5.29.15, &ExtnType KeyUsage }. */
    toString(): string {
        return this.settings.length === 0 ? "{ }" : "{ " + this.settings.join(", ") + " }";
    }
}

/**
 * An element of an object set as written: an object in place, or a reference to an object or to a set.
 * @internal
 */
export class Asn1ObjectSetElement {
    object: Asn1Object | null = null;
    set: Asn1ObjectSet | null = null;
    reference: string | null = null;

    // object.&field: the object, or the objects of the set, the object gives for the field.
    field: string | null = null;

    // Name{...}: a parameterized object or object set. Where the "{" is among the tokens of the
    // module, and what was given for the parameters of the type the element is written in.
    argumentsStart = -1;
    environment: Map<string, Asn1Argument> | null = null;

    // The elements joined with "|" or UNION, or with "^" or INTERSECTION; what EXCEPT takes away.
    union: Asn1ObjectSetElement[] | null = null;
    intersection: Asn1ObjectSetElement[] | null = null;
    except: Asn1ObjectSetElement | null = null;

    // ALL EXCEPT ...: the objects of the class that are known, without those taken away.
    allOfClass = false;
    line = 0;
    column = 0;

    /** True for one object or one set alone, as written. */
    get isPlain(): boolean {
        return this.union === null && this.intersection === null && this.except === null && this.field === null &&
            this.argumentsStart < 0 && !this.allOfClass;
    }

    /** This element and those it is made of. */
    *all(): IterableIterator<Asn1ObjectSetElement> {
        yield this;
        const parts = [...(this.union ?? []), ...(this.intersection ?? []), ...(this.except !== null ? [this.except] : [])];
        for (const part of parts) {
            yield* part.all();
        }
    }
}

/** An information object set (X.681 12): the rows of a table, e.g. the extensions a certificate can have. */
export class Asn1ObjectSet {
    /** The name; null for a set written in place, inside an object. */
    readonly name: string | null;

    readonly class: Asn1Class;

    /** The module the set is defined in. */
    readonly module: Asn1Module;

    /** @internal */ readonly elements: Asn1ObjectSetElement[] = [];

    /**
     * The objects of the set, those of the sets it refers to included, each once, in the order they
     * are written.
     */
    objects: Asn1Object[] = [];

    /** True if the set has an extension marker ("..."): objects not listed can be met. */
    isExtensible = false;

    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(name: string | null, objectClass: Asn1Class, module: Asn1Module, line: number, column: number) {
        this.name = name;
        this.class = objectClass;
        this.module = module;
        this.line = line;
        this.column = column;
    }

    /**
     * The object with the given OBJECT IDENTIFIER (dotted) in the given field, e.g.
     * find("id", "2.5.29.15"); null if the set has no such object.
     */
    find(field: string, objectIdentifier: string): Asn1Object | null {
        if (typeof objectIdentifier !== "string") {
            throw new TypeError("The object identifier must be a string.");
        }
        return this.objects.find(o => o.get(field)?.value?.objectIdentifier === objectIdentifier) ?? null;
    }

    /** The names of the objects (their fields, for objects written in place), e.g. "{ ext-KeyUsage | ext-BasicConstraints, ... }". */
    toString(): string {
        let text = "{ " + this.objects.map(o => o.name ?? o.toString()).join(" | ");
        if (this.isExtensible) {
            text += this.objects.length > 0 ? ", ..." : "...";
        }
        return text + " }";
    }
}
