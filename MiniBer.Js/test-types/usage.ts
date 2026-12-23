/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// The generated types, used as a program would: this file is compiled with them (test/generator.test.js),
// so that a type that doesn't describe its values is an error of the compiler, and then run.

import { Asn1ParseError, Asn1Time, BitString, DecodeOptions, EncodingRules, Node, encode } from "miniber";
import type { Asn1Codec } from "miniber";
import { ContentInfo, SignedData, idSignedData } from "./generated/CryptographicMessageSyntax-2010.js";
import type { SignerInfo } from "./generated/CryptographicMessageSyntax-2010.js";
import { LDAPMessage } from "./generated/Lightweight-Directory-Access-Protocol-V3.js";
import { Basket, Boxed, Capped, Choice, Grade, Holder, Level, Measure, Numbers, Pick, Small, maxWide } from "./generated/MiniBerChecks.js";
import type { PairBoolean } from "./generated/MiniBerChecks.js";
import { Certificate, Extension, Time } from "./generated/PKIX1Explicit88.js";
import type { AlgorithmIdentifier, Name, TBSCertificate } from "./generated/PKIX1Explicit88.js";
import { BasicConstraints, KeyUsage, idCeBasicConstraints, idCeKeyUsage } from "./generated/PKIX1Implicit88.js";
import { Item, Order, Payment, Status, idShop } from "./generated/Shop.js";
import { schema } from "./generated/asn1Schema.js";
import { Note } from "./generated/lines/Lines.js";
import { schema as linesSchema } from "./generated/lines/asn1Schema.js";

// Types that are the same, for the compiler.
type Same<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
function same<A, B>(_proof: Same<A, B>): void { /* checked by the compiler */ }

same<Status, "received" | "shipped" | "delivered">(true);
same<Payment, { card: Uint8Array } | { cash: null }>(true);
same<Item, { code: string; quantity: number }>(true);
same<Order["id"], number>(true);
same<Order["express"], boolean | undefined>(true);
same<Order["payment"], Payment | undefined>(true);
same<Order["unknownExtensions"], Node[] | undefined>(true);
same<Level, "low" | "high">(true);
same<Grade, "a" | "b" | bigint>(true);
same<Pick, { none: null } | { some: bigint }>(true);
same<Small, { n: number; level: Level; wide: number }>(true);
same<Basket, { items: bigint[]; notes?: string[] }>(true);
same<Holder["pair"], PairBoolean>(true);
same<Numbers["tail"], Numbers | undefined>(true);
same<Capped, { value: number; values: number[] }>(true);
same<Boxed["levelDecoded"], Level | undefined>(true);
same<Choice["value"], Node | undefined>(true);
same<Time, { utcTime: Asn1Time } | { generalTime: Asn1Time }>(true);
same<AlgorithmIdentifier, { algorithm: string; parameters?: Node }>(true);
same<TBSCertificate["serialNumber"], bigint>(true);
same<Certificate["signature"], BitString>(true);
same<Extension, { extnID: string; critical?: boolean; extnValue: Uint8Array }>(true);
same<ContentInfo["contentDecoded"], unknown>(true);
same<typeof idShop, "1.2.380.1">(true);
same<typeof maxWide, 5000000000>(true);
same<typeof Order, Asn1Codec<Order>>(true);

// What the compiler refuses.
// @ts-expect-error a status that is not one
export const wrongStatus: Status = "lost";
// @ts-expect-error a component is missing
export const wrongItem: Item = { code: "A-100" };
// @ts-expect-error a component that is not there
export const wrongItem2: Item = { code: "A-100", quantity: 1, colour: "red" };
// @ts-expect-error not an alternative
export const wrongPayment: Payment = { cheque: null };
// @ts-expect-error a bigint where the range makes it a number
export const wrongQuantity: Item = { code: "A-100", quantity: 1n };

const hex = (bytes: Uint8Array): string => Array.from(bytes, b => b.toString(16).toUpperCase().padStart(2, "0")).join(" ");

const ascii = (text: string): Uint8Array => Uint8Array.from(text, c => c.charCodeAt(0));

export interface Data {
    certificate: Uint8Array;
    signedCms: Uint8Array;
}

/** @param equal Fails the test if the two are not equal. */
export function run(equal: (actual: unknown, expected: unknown, what: string) => void, data: Data): void {
    // The guide's example.
    const order: Order = {
        id: 42,
        customer: "Mario Rossi",
        status: "shipped",
        items: [{ code: "A-100", quantity: 2 }, { code: "B-200", quantity: 1 }],
        payment: { cash: null },
    };
    const der = Order.encode(order);
    equal(hex(der), hex(schema().encode("Order", {
        id: 42, customer: "Mario Rossi", status: "shipped", items: [{ code: "A-100", quantity: 2 }, { code: "B-200", quantity: 1 }],
        payment: { cash: null },
    })), "Order.encode");
    const back = Order.decode(der, DecodeOptions.RequireDer);
    equal(back.express, false, "the DEFAULT is given");
    equal(back.id + back.items.length, 44, "numbers are numbers");
    equal(back.items.map(i => i.code).join(), "A-100,B-200", "items");
    equal(back.payment !== undefined && "cash" in back.payment, true, "the alternative");
    equal(back.unknownExtensions, undefined, "no extensions");
    equal(hex(Order.encode(back)), hex(der), "Order round trip");
    equal(Order.toJson(order), '{"id":42,"customer":"Mario Rossi","status":"shipped","items":[{"code":"A-100","quantity":2},' +
        '{"code":"B-200","quantity":1}],"payment":{"cash":null}}', "Order.toJson");
    equal(hex(Order.encode(Order.fromJson(Order.toJson(order)))), hex(der), "JSON round trip");
    equal(hex(Order.encode(Order.fromXml(Order.toXml(order, true)))), hex(der), "XML round trip");
    equal(hex(Status.encode("delivered")), "0A 01 02", "Status.encode");
    equal(Status.decode(Uint8Array.of(0x0a, 0x01, 0x01)), "shipped", "Status.decode");
    equal(hex(Order.encode({ ...order, express: true }, EncodingRules.Ber)).includes("FF"), true, "express");
    equal(idShop, "1.2.380.1", "idShop");
    const payment: Payment = { card: Uint8Array.of(1, 2) };
    equal("card" in payment ? payment.card.length : -1, 2, "narrowing");

    // What a later version adds is kept.
    const later = Uint8Array.from([...der.subarray(0, 1), der[1]! + 3, ...der.subarray(2), 0x9f, 0x63, 0x00]);
    const kept = Order.decode(later);
    equal(kept.unknownExtensions?.length, 1, "unknownExtensions");
    equal(hex(Order.encode(kept)), hex(later), "extensions are encoded back");

    // Values out of their types.
    let message = "";
    try {
        Small.decode(Small.schema.encode("Small", { n: 2n ** 60n, level: "low", wide: 0 }));
    } catch (ex) {
        if (!(ex instanceof Asn1ParseError)) throw ex;
        message = ex.message;
    }
    equal(message, "n: 1152921504606846976 is out of the range of its type, and doesn't fit a number.", "a number that doesn't fit");
    equal(Small.decode(Small.encode({ n: 5000, level: "high", wide: maxWide })).n, 5000, "out of the range, but a number");
    equal(Grade.decode(Uint8Array.of(0x0a, 0x01, 0x07)), 7n, "an item of a later version");
    try {
        message = "";
        Level.decode(Uint8Array.of(0x0a, 0x01, 0x07));
    } catch (ex) {
        if (!(ex instanceof Asn1ParseError)) throw ex;
        message = ex.message;
    }
    equal(message.includes("is not an item of"), true, "an item that is not one: " + message);

    equal(Measure.decode(Measure.encode({ weight: 1.5 })).weight, 1.5, "REAL");
    equal(Basket.decode(Basket.encode({ items: [1n, 2n ** 70n] })).items[1], 2n ** 70n, "bigint");
    const holder = Holder.decode(Holder.encode({ id: 1n, pair: { first: true, second: false }, other: { first: "a", second: "b" } }));
    equal(holder.pair.first && !holder.pair.second && holder.other?.second === "b" && holder.same === undefined, true, "parameterized types");
    equal(Numbers.decode(Numbers.encode({ head: 1, tail: { head: 2, tail: { head: 3 } } })).tail?.tail?.head, 3, "a type inside itself");
    equal(Pick.decode(Pick.encode({ some: 5n })), { some: 5n }, "CHOICE");

    // A type found in an object set, and one in a contents constraint: decoded beside the value as it is encoded.
    const choice = Choice.decode(Choice.encode({ id: 1n, value: Node.enumerated(1) }));
    equal(choice.valueDecoded, "high", "valueDecoded");
    equal(hex(Choice.encode(choice)), "30 08 80 01 01 A1 03 0A 01 01", "the decoded value is not used to encode");
    const boxed = Boxed.decode(Boxed.encode({ level: Level.encode("high") }));
    const level: Level | undefined = boxed.levelDecoded;
    equal(level, "high", "levelDecoded");

    // An X.509 certificate.
    const certificate = Certificate.decode(data.certificate, DecodeOptions.RequireDer);
    equal(hex(Certificate.encode(certificate)), hex(data.certificate), "certificate round trip");
    const tbs: TBSCertificate = certificate.tbsCertificate;
    const notAfter = "utcTime" in tbs.validity.notAfter ? tbs.validity.notAfter.utcTime : tbs.validity.notAfter.generalTime;
    equal(notAfter.date.getTime() > tbs.serialNumber * 0n, true, "notAfter");
    const subject: Name = tbs.subject;
    equal(subject.rdnSequence.length > 0 && subject.rdnSequence[0]![0]!.type.startsWith("2.5.4."), true, "subject");
    equal(certificate.signature.length % 8, 0, "signature");
    for (const extension of tbs.extensions ?? []) {
        if (extension.extnID === idCeKeyUsage) {
            const usage: KeyUsage = KeyUsage.decode(extension.extnValue);
            equal(usage.every(bit => KeyUsage.type.resolve()!.namedNumbers.some(n => n.name === bit)), true, "KeyUsage");
        } else if (extension.extnID === idCeBasicConstraints) {
            equal(typeof BasicConstraints.decode(extension.extnValue).cA, "boolean", "BasicConstraints");
        }
    }
    const keyUsage: Extension = { extnID: idCeKeyUsage, extnValue: KeyUsage.encode(["digitalSignature", "keyCertSign"]) };
    equal(hex(Extension.encode(keyUsage)), "30 0B 06 03 55 1D 0F 04 04 03 02 02 84", "the guide's extension");
    equal(Extension.decode(Extension.encode(keyUsage)).critical, false, "critical");

    // A CMS message: the content is of the type its identifier says.
    const cms = ContentInfo.decode(data.signedCms);
    equal(cms.contentType, idSignedData, "contentType");
    const signed = cms.contentDecoded as SignedData;
    const signer: SignerInfo = signed.signerInfos[0]!;
    equal(signer.signature.length > 0 && signed.digestAlgorithms.length > 0, true, "SignedData");
    equal(hex(SignedData.encode(signed, EncodingRules.Der)), hex(encode(cms.content)), "SignedData round trip");
    equal(hex(ContentInfo.encode(cms)), hex(data.signedCms), "CMS round trip");

    // LDAP: a CHOICE written inside a component.
    const bind = LDAPMessage.encode({
        messageID: 1,
        protocolOp: { bindRequest: { version: 3, name: ascii("cn=admin"), authentication: { simple: ascii("secret") } } },
    });
    const message1 = LDAPMessage.decode(bind);
    equal("bindRequest" in message1.protocolOp && hex(message1.protocolOp.bindRequest.name), hex(ascii("cn=admin")), "LDAP");
    equal(hex(LDAPMessage.encode(message1)), hex(bind), "LDAP round trip");

    // A module whose lines end with CR LF: the two are in the values of its quoted strings.
    equal(linesSchema().getValue("greeting").value.text, "a\r\nb", "a value with a line break");
    equal(Note.decode(Uint8Array.of(0x30, 0x00)).text, 'c\r\n"d"\r\n', "a DEFAULT with line breaks");
    equal(hex(Note.encode({ text: 'c\r\n"d"\r\n' })), "30 00", "the DEFAULT with line breaks is left out");
    equal(hex(Note.encode({ text: 'c\n"d"\n' })), "30 08 0C 06 63 0A 22 64 22 0A", "another text is written");
}
