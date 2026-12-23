/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { test } from "node:test";
import { Asn1ParseError, Asn1Schema, DecodeOptions } from "../dist/index.js";

const hex = bytes => Array.from(bytes, b => b.toString(16).toUpperCase().padStart(2, "0")).join(" ");

const schema = Asn1Schema.parse(`
Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
  Order ::= SEQUENCE { number INTEGER (1..99999), customer UTF8String, urgent BOOLEAN DEFAULT FALSE,
    state ENUMERATED { open(0), shipped(1) }, pay CHOICE { cash NULL, card UTF8String },
    lines SEQUENCE OF Line, ... }
  Line ::= SEQUENCE { item UTF8String, quantity INTEGER { one(1), dozen(12) } }
  R ::= REAL
  S ::= UTF8String
  Deep ::= SEQUENCE { next Deep OPTIONAL, ... }
END`);

const order = { number: 7, customer: "Ada", state: "shipped", pay: { cash: null }, lines: [{ item: "pen", quantity: 12 }] };

test("a value is written as JSON and read back", () => {
    const json = schema.toJson("Order", order);
    assert.equal(json, '{"number":7,"customer":"Ada","state":"shipped","pay":{"cash":null},"lines":[{"item":"pen","quantity":12}]}');
    const element = schema.fromJson(json, "Order");
    assert.equal(element.field("number").integer, 7n);
    assert.equal(element.field("urgent").isDefault, true);
    assert.equal(hex(schema.encodeElement(element)), hex(schema.encode("Order", order)));
    assert.equal(schema.toJson(element), json);
    assert.equal(schema.toJson(element, false), json);
    assert.equal(schema.toJson(schema.getType("Order"), order, false), json);
    assert.equal(schema.toJson(element, true), schema.toJson("Order", order, true));
    assert.equal(schema.toJson("Line", { item: "a", quantity: 1 }, true), '{\n  "item": "a",\n  "quantity": 1\n}');
    assert.equal(JSON.parse(schema.toJson(element, true)).lines[0].item, "pen");
});

test("a value is written as XML and read back", () => {
    const xml = schema.toXml("Order", order);
    assert.equal(xml, "<Order><number>7</number><customer>Ada</customer><state><shipped/></state><pay><cash/></pay>" +
        "<lines><Line><item>pen</item><quantity><dozen/></quantity></Line></lines></Order>");
    const element = schema.fromXml(xml, "Order");
    assert.equal(element.get("lines").items[0].field("quantity").namedValue, "dozen");
    assert.equal(hex(schema.encodeElement(element)), hex(schema.encode("Order", order)));
    assert.equal(schema.toXml(element), xml);
    assert.equal(schema.toXml(schema.getType("Order"), order), xml);
    assert.equal(schema.toXml("Line", { item: "a", quantity: 2 }, true), "<Line>\n  <item>a</item>\n  <quantity>2</quantity>\n</Line>");
    assert.equal(schema.toXml(element, true), schema.toXml("Order", order, true));
});

test("the constraints are checked when asked", () => {
    const json = '{"number":0,"customer":"Ada","state":"open","pay":{"cash":null},"lines":[]}';
    assert.equal(schema.fromJson(json, "Order").field("number").integer, 0n);
    assert.throws(() => schema.fromJson(json, "Order", DecodeOptions.CheckConstraints), /Order\.number: the INTEGER is not allowed/);
    const xml = "<Order><number>0</number><customer>Ada</customer><state><open/></state><pay><cash/></pay><lines/></Order>";
    assert.throws(() => schema.fromXml(xml, "Order", DecodeOptions.CheckConstraints), Asn1ParseError);
});

test("what is not valid throws Asn1ParseError, what is not text TypeError", () => {
    assert.throws(() => schema.fromJson("{", "Order"), ex => ex instanceof Asn1ParseError && ex.message.startsWith("Invalid JSON: "));
    assert.throws(() => schema.fromJson('{"number":7,"customer":"Ada","state":"closed","pay":{"cash":null},"lines":[]}', "Order"),
        /: Invalid JSON value: Order\.state: closed is not a named number/);
    assert.throws(() => schema.fromXml("<Order><state><closed/></state></Order>", "Order"), /: Invalid XML value: /);
    assert.throws(() => schema.fromJson(5, "Order"), TypeError);
    assert.throws(() => schema.fromXml(null, "Order"), TypeError);
    assert.throws(() => schema.fromJson("1", "Nothing"), RangeError);
    assert.throws(() => schema.toJson("Order", { number: 1 }), RangeError);
});

test("reals are written as .NET writes them", () => {
    const cases = [
        [0, "0"], [1.5, "1.5"], [-3, "-3"], [0.1, "0.1"], [0.0001, "0.0001"], [0.00001, "1E-05"], [-2.5e-7, "-2.5E-07"],
        [123456789012345, "123456789012345"], [1e15, "1000000000000000"], [1e16, "10000000000000000"],
        [12345678901234568, "12345678901234568"], [1e17, "1E+17"], [1.2345678901234568e17, "1.2345678901234568E+17"],
        [1e20, "1E+20"], [1.7976931348623157e308, "1.7976931348623157E+308"], [5e-324, "5E-324"], [-12345600, "-12345600"],
    ];
    for (const [value, text] of cases) {
        assert.equal(schema.toJson("R", value), text);
        assert.equal(schema.toXml("R", value), `<R>${text}</R>`);
        assert.equal(schema.fromJson(text, "R").real, value);
        assert.equal(schema.fromXml(`<R>${text}</R>`, "R").real, value);
    }
    assert.equal(schema.toJson("R", -0), '"-0"');
    assert.equal(schema.toXml("R", NaN), "<R><NOT-A-NUMBER/></R>");
    assert.equal(schema.fromXml("<R>Infinity</R>", "R").real, Infinity);
    assert.equal(schema.fromXml("<R>-Infinity</R>", "R").real, -Infinity);
});

test("strings in JSON and XML", () => {
    const text = 'quote " backslash \\ tab \t line \n return \r bell \u0007 € 𝄞';
    const json = schema.toJson("S", text);
    assert.equal(json, '"quote \\" backslash \\\\ tab \\t line \\n return \\r bell \\u0007 € 𝄞"');
    assert.equal(JSON.parse(json), text);
    assert.equal(schema.fromJson(json, "S").text, text);
    assert.equal(schema.fromJson('"\\b\\f\\/\\u00e8"', "S").text, "\b\f/è");

    assert.equal(schema.toXml("S", "a<b>&c\r\n"), "<S>a&lt;b&gt;&amp;c&#13;\n</S>");
    assert.equal(schema.fromXml(schema.toXml("S", "a<b>&c\r\n d "), "S").text, "a<b>&c\r\n d ");
    assert.throws(() => schema.toXml("S", "bell \u0007"), ex => ex instanceof RangeError && ex.message === "Character U+0007 can't be written in XML.");
    // XML 2.11: a line break in the text is one line feed, however it is written.
    assert.equal(schema.fromXml("<S>a\r\nb\rc\nd<![CDATA[\r\n<e>]]></S>", "S").text, "a\nb\nc\nd\n<e>");
    assert.equal(schema.fromXml("<S>&#x1D11E;&#8364;</S>", "S").text, "𝄞€");
});

test("the XML reader refuses what it should", () => {
    const bad = [
        '<!DOCTYPE S [<!ENTITY x "y">]><S>&x;</S>', "<S>&x;</S>", "<S>&#0;</S>", "<S>&#xD800;</S>", "<S>&#x110000;</S>", "<S>&amp</S>",
        "<S>a", "<S>a</T>", "<S>a</S>b", "<S>a</S><S/>", "text", "", "<S", "<S a>x</S>", "<S a=1>x</S>", "<S a='1'b='2'>x</S>",
        "<S a='<'>x</S>", "<S><!-- c </S>", "<S><![CDATA[ c </S>", "<S><?pi </S>", "<S>\u0001</S>", "<S></ S>", "<S></S x>", "</S>",
        "<1/>", "<?xml version='1.0'?>", "<!-- only a comment -->",
    ];
    for (const xml of bad) {
        assert.throws(() => schema.fromXml(xml, "S"), ex => ex instanceof Asn1ParseError && ex.message.startsWith("Invalid XML: "), xml);
    }
    assert.throws(() => schema.fromXml("<S>\n  <a>\n</S>", "S"), /: Invalid XML: <\/a> expected, found <\/S> \(line 3, position 1\)\.$/);
    assert.throws(() => schema.fromXml("<T/>", "S"), /: S: element <S> expected, found <T> \(line 1, position 2\)\.$/);
    assert.equal(schema.fromXml("<?xml version='1.0'?>\n<!-- c --><?pi x?>\n<p:S xmlns:p='urn:x' a = \"1\">x<!-- c --><?pi?>y</p:S>\n<!-- c -->\n", "S").text, "xy");
});

test("deep nesting is refused, not followed", () => {
    const depth = 200_000;
    assert.throws(() => schema.fromJson("[".repeat(depth), "Deep"), /more than 64 levels of nesting/);
    // Elements of a later version are skipped, but not however deep they go: nothing is read beyond
    // the levels a value can have.
    const unknown = depth => "<x>".repeat(depth) + "</x>".repeat(depth);
    assert.equal(schema.fromXml(`<Deep>${unknown(64)}</Deep>`, "Deep").fields.length, 0);
    assert.throws(() => schema.fromXml(`<Deep>${unknown(65)}</Deep>`, "Deep"),
        /: Invalid XML: more than 64 levels of nesting \(line 1, position 200\)\.$/);
    assert.throws(() => schema.fromXml(`<Deep>${unknown(depth)}</Deep>`, "Deep"), /more than 64 levels of nesting/);
    assert.throws(() => schema.fromXml("<Deep>" + "<next>".repeat(100) + "</next>".repeat(100) + "</Deep>", "Deep"),
        /more than 64 levels of nesting/);
    assert.throws(() => schema.fromXml(`<S>${unknown(depth)}</S>`, "S"), /more than 64 levels of nesting/);
    assert.throws(() => schema.fromXml(`<S>${unknown(3)}</S>`, "S"), /text expected, found elements/);
});

test("the XML reader takes what an XML reader takes, and no more", () => {
    const declaration = '<?xml version="1.0"?>';
    assert.equal(schema.fromXml(`${declaration}<S>a</S>`, "S").text, "a");
    assert.equal(schema.fromXml(`${declaration}\n<?other xml?><S>a<?xml-like?></S><?last?>`, "S").text, "a");
    const refused = [
        // The declaration is the very first thing of the document, or it is not there (XML 2.8).
        [` ${declaration}<S>a</S>`, /an XML declaration is allowed only at the start of the document \(line 1, position 2\)/],
        [`\n${declaration}<S>a</S>`, /an XML declaration is allowed only at the start/],
        [`<!-- c -->${declaration}<S>a</S>`, /an XML declaration is allowed only at the start/],
        [`${declaration}${declaration}<S>a</S>`, /an XML declaration is allowed only at the start/],
        [`<S>a${declaration}</S>`, /an XML declaration is allowed only at the start/],
        [`<S>a</S>${declaration}`, /an XML declaration is allowed only at the start/],
        [`<Deep><next>${declaration}</next></Deep>`, /an XML declaration is allowed only at the start/],
        // No other processing instruction has its name (2.6).
        ['<?XML version="1.0"?><S>a</S>', /an XML declaration is allowed only at the start/],
        ["<S>a<?Xml?></S>", /an XML declaration is allowed only at the start/],
        ["<S>a<? x?></S>", /a name expected/],
        // The end of a CDATA section, in text (2.4).
        ["<S>a]]>b</S>", /"\]\]>" is not allowed in text \(line 1, position 5\)/],
        ["<S>]]></S>", /"\]\]>" is not allowed in text/],
        ["<S><![CDATA[a]]>]]></S>", /"\]\]>" is not allowed in text/],
    ];
    for (const [xml, message] of refused) {
        assert.throws(() => schema.fromXml(xml, xml.includes("Deep") ? "Deep" : "S"), error =>
            error instanceof Asn1ParseError && message.test(error.message), xml);
    }
    // What only looks like it.
    assert.equal(schema.fromXml("<S>a]]&gt;b]] >c]>d</S>", "S").text, "a]]>b]] >c]>d");
    assert.equal(schema.fromXml("<S><![CDATA[a]]]]><![CDATA[>b]]></S>", "S").text, "a]]>b");
    assert.equal(schema.fromXml(schema.toXml("S", "a]]>b"), "S").text, "a]]>b");
});

test("the XML declaration is read, not skipped", () => {
    const taken = [
        '<?xml version="1.0"?>', "<?xml version='1.0'?>", '<?xml  version = "1.0" ?>', '<?xml\tversion="1.0"\n?>',
        '<?xml version="1.0" encoding="UTF-8"?>', "<?xml version='1.0' encoding='utf-16'?>",
        // The encoding is not looked at: the text is characters already.
        '<?xml version="1.0" encoding=""?>', '<?xml version="1.0" encoding="no-such-encoding"?>',
        '<?xml version="1.0" standalone="yes"?>', "<?xml version='1.0' standalone='no'?>",
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>', '<?xml version="1.0" encoding=\'UTF-8\' standalone = "no" ?>',
        // Other processing instructions are skipped, whatever they hold.
        '<?xml-stylesheet href="a"?>', '<?pi version="9"?>', '<?xml version="1.0"?><?xml-stylesheet href="a"?><?pi version="9"?>',
    ];
    for (const start of taken) {
        assert.equal(schema.fromXml(`${start}<S>a</S>`, "S").text, "a", start);
    }
    const refused = [
        // The version is 1.0 (the .NET library takes 1.00 as well).
        ['<?xml version="1.1"?>', /the version of XML must be 1\.0 \(line 1, position 15\)/],
        ['<?xml version="2.0"?>', /the version of XML must be 1\.0/],
        ['<?xml version="1.00"?>', /the version of XML must be 1\.0/],
        ['<?xml version=""?>', /the version of XML must be 1\.0/],
        // It is there, and comes first.
        ["<?xml?>", /the XML declaration has no version \(line 1, position 6\)/],
        ["<?xml ?>", /the XML declaration has no version/],
        ['<?xml encoding="UTF-8"?>', /the XML declaration must start with the version \(line 1, position 7\)/],
        ['<?xml standalone="yes"?>', /the XML declaration must start with the version/],
        // standalone is yes or no, after the encoding.
        ['<?xml version="1.0" standalone="maybe"?>', /standalone must be "yes" or "no"/],
        ['<?xml version="1.0" standalone="yes" encoding="UTF-8"?>', /once and in this order/],
        // Nothing else, and nothing twice.
        ['<?xml version="1.0" foo="bar"?>', /once and in this order/],
        ['<?xml version="1.0" version="1.0"?>', /once and in this order/],
        ['<?xml version="1.0" encoding="a" encoding="b"?>', /once and in this order/],
        ['<?xml version="1.0" standalone="yes" standalone="yes"?>', /once and in this order/],
        // White space between one and the next.
        ['<?xml version="1.0"encoding="UTF-8"?>', /white space or "\?>" expected in the XML declaration \(line 1, position 20\)/],
        ['<?xml version="1.0" encoding="UTF-8"standalone="yes"?>', /white space or "\?>" expected/],
        // Values in quotes, the same at both ends.
        ["<?xml version=1.0?>", /a value in quotes expected/],
        ['<?xml version="1.0?>', /a value in quotes expected/],
        ["<?xml version=\"1.0'?>", /a value in quotes expected/],
        ['<?xml version="1.0" encoding=UTF-8?>', /a value in quotes expected/],
        ['<?xml version?>', /"=" expected in the XML declaration/],
        ['<?xml version="1.0" garbage?>', /once and in this order/],
        ['<?xml version="1.0" ?', /once and in this order|white space/],
        ['<?xml version="1.0"', /white space or "\?>" expected/],
        // The name of the declaration, in the case it has.
        ['<?XML version="1.0"?>', /an XML declaration is allowed only at the start/],
        ['<?Xml version="1.0"?>', /an XML declaration is allowed only at the start/],
    ];
    for (const [start, message] of refused) {
        assert.throws(() => schema.fromXml(`${start}<S>a</S>`, "S"), error =>
            error instanceof Asn1ParseError && error.message.startsWith("Invalid XML: ") && message.test(error.message), start);
    }
});
