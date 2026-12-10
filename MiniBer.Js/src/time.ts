/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// Times are kept in ticks, tenths of a microsecond, as the .NET library keeps them: a Date alone
// would lose what is beyond the millisecond, and the offset from UTC the value was written with.

const TICKS_PER_MILLISECOND = 10_000n;
const TICKS_PER_SECOND = 10_000_000n;

/** The first and the last instant a time can be: years 1 to 9999, in ticks from 1970. */
const MIN_TICKS = -621_355_968_000_000_000n;
const MAX_TICKS = 2_534_023_007_999_999_999n;

/**
 * A point in time as UTCTime and GeneralizedTime give it: the instant, to the tenth of a
 * microsecond, and the offset from UTC it was written with.
 */
export class Asn1Time {
    /** Tenths of a microsecond from 1970-01-01T00:00:00Z. */
    readonly unixTicks: bigint;

    /** The offset from UTC the time was written with, in minutes; 0 for UTC and for a time without one. */
    readonly offsetMinutes: number;

    constructor(unixTicks: bigint, offsetMinutes = 0) {
        if (typeof unixTicks !== "bigint" || unixTicks < MIN_TICKS || unixTicks > MAX_TICKS) {
            throw new RangeError("The time must be in the years 1 to 9999.");
        }
        if (!Number.isInteger(offsetMinutes) || offsetMinutes < -840 || offsetMinutes > 840) {
            throw new RangeError("The offset must be within 14 hours.");
        }
        this.unixTicks = unixTicks;
        this.offsetMinutes = offsetMinutes;
    }

    /** The time of a Date, in UTC. */
    static fromDate(date: Date): Asn1Time {
        const ms = date.getTime();
        if (Number.isNaN(ms)) {
            throw new RangeError("The date is not valid.");
        }
        return new Asn1Time(BigInt(ms) * TICKS_PER_MILLISECOND, 0);
    }

    /** The instant as a Date: what is beyond the millisecond is dropped. */
    get date(): Date {
        return new Date(Number(floorDiv(this.unixTicks, TICKS_PER_MILLISECOND)));
    }

    /** The part of the instant beyond the whole second, in tenths of a microsecond (0 to 9999999). */
    get fractionTicks(): number {
        return Number(this.unixTicks - floorDiv(this.unixTicks, TICKS_PER_SECOND) * TICKS_PER_SECOND);
    }

    /** Whether the other time is the same instant, whatever the offsets. */
    equals(other: Asn1Time | null | undefined): boolean {
        return other != null && this.unixTicks === other.unixTicks;
    }

    /** ISO 8601, in UTC, with the fraction of the second if there is one: 2026-12-10T08:30:00.25Z. */
    toString(): string {
        const whole = new Date(Number(floorDiv(this.unixTicks, TICKS_PER_SECOND) * 1000n));
        const text = `${pad(whole.getUTCFullYear(), 4)}-${pad(whole.getUTCMonth() + 1, 2)}-${pad(whole.getUTCDate(), 2)}` +
            `T${pad(whole.getUTCHours(), 2)}:${pad(whole.getUTCMinutes(), 2)}:${pad(whole.getUTCSeconds(), 2)}`;
        const fraction = this.fractionTicks;
        return text + (fraction === 0 ? "" : "." + fractionDigits(fraction)) + "Z";
    }
}

function floorDiv(a: bigint, b: bigint): bigint {
    const q = a / b;
    return a % b !== 0n && a < 0n ? q - 1n : q;
}

/**
 * The fraction of a second, given in ticks, as its digits without the zeros at the end.
 * @internal
 */
export function fractionDigits(fractionTicks: number): string {
    const digits = pad(fractionTicks, 7);
    let end = digits.length;
    while (end > 0 && digits[end - 1] === "0") end--;
    return digits.substring(0, end);
}

/** @internal */
export function pad(value: number, digits: number): string {
    return String(value).padStart(digits, "0");
}

function daysInMonth(year: number, month: number): number {
    if (month === 2) {
        return (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0 ? 29 : 28;
    }
    return month === 4 || month === 6 || month === 9 || month === 11 ? 30 : 31;
}

/**
 * The time of a date and a time of day at an offset from UTC, plus a fraction; null if it is not
 * a date, not a time of day, or not in the years 1 to 9999.
 * @internal
 */
export function buildTime(year: number, month: number, day: number, hour: number, minute: number, second: number,
    fractionTicks: bigint, offsetMinutes: number | null): Asn1Time | null {
    const offset = offsetMinutes ?? 0;
    if (year < 1 || year > 9999 || month < 1 || month > 12 || day < 1 || day > daysInMonth(year, month) ||
        hour > 23 || minute > 59 || second > 59 || offset < -840 || offset > 840) {
        return null;
    }
    // Years before 100 are not what Date.UTC takes them for: the year is set afterwards.
    const date = new Date(Date.UTC(2000, month - 1, day, hour, minute, second));
    date.setUTCFullYear(year);
    const ticks = (BigInt(date.getTime()) - BigInt(offset) * 60_000n) * TICKS_PER_MILLISECOND;
    // The time itself must be in the years 1 to 9999, and so must it be with the fraction.
    if (ticks < MIN_TICKS || ticks > MAX_TICKS || ticks + fractionTicks > MAX_TICKS) {
        return null;
    }
    return new Asn1Time(ticks + fractionTicks, offset);
}
