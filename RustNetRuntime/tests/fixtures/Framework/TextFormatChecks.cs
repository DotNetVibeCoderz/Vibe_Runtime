// Text: cultures, normal forms, dates with offsets, time zones.
namespace Checked
{

static class TextFormatChecks
{
    public static void Run()
    {
        Printed.Compare("assorted text", Plain.Passage.Run, """
            111277611
            20,40,60,80,100,120,140,160,180,200
            5050
            a2 b1 c1
            DivideByZeroException
            1,2 2 1|2 b
            q,z,a1
            vTrue
            2y
            5 BitVector32{00000000000000000000000000000101}
            1
            1
            2 False 2
            True False
            b1
            1 1
            2
            a 1
            0
            5 <-7; 24> <0; 1> <-6.999999999999998; 24.000000000000004>
            &lt;a&amp;b&gt;&quot;&#39;a+b%26c%3d%c3%a92 x<é&
            2 6 10 15
            """);
        Printed.Compare("searching", Searching.P.Body, """
            1 True True 3 4
            3
            2
            6
            170141183460469231731687303715884105727 56713727820156410577229101238628035242 25 -170141183460469231731687303715884105728 77 7FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF 1267650600228229401496703205376
            1.5 3 1.5 65500 2.25 15872 True
            1448 7 15
            52 2027-03-24
            12345.5
            987 3
            """);
        Printed.Compare("cultures", Cultures.Passage.Body, """
            True
            0
            0
            6 4 True True
            1 -1 3
            0 True abc
            Index was out of range. Must be non-negative and less than or equal to the size of the collection. (Parameter 'startIndex')
            Value of flags is invalid. (Parameter 'options')
            en-US1033
            1,9,3,2,8,
            7,7,3,2,8,
            Collection is read-only.
            Collection was of a fixed size.
            5,7,3,2,8,
            5,100,3,2,8,
            100,3,
            5,3,100,2,8,
            0 4 0 FalseTrue
            a,z,
            Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'index')
            Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.
            True n=005 é    s
            True2025-02-03
            True01:02:03
            Done é2 Doneé2Done😀2OtherSymbol
            10.0.0.1 1.2.3.4 True4True10.1.0.0/16
            1.2.3 FalseTrue3121.5
            23 2
            """);
        Printed.Compare("normal forms", Normal.Passage.Body, """
            -> FormC True
            -> FormD True
            -> FormKC True
            -> FormKD True
            0061 0062 0063 -> FormC 0061 0062 0063 True
            0061 0062 0063 -> FormD 0061 0062 0063 True
            0061 0062 0063 -> FormKC 0061 0062 0063 True
            0061 0062 0063 -> FormKD 0061 0062 0063 True
            00E9 -> FormC 00E9 True
            00E9 -> FormD 0065 0301 False
            00E9 -> FormKC 00E9 True
            00E9 -> FormKD 0065 0301 False
            0065 0301 -> FormC 00E9 False
            0065 0301 -> FormD 0065 0301 True
            0065 0301 -> FormKC 00E9 False
            0065 0301 -> FormKD 0065 0301 True
            1E69 -> FormC 1E69 True
            1E69 -> FormD 0073 0323 0307 False
            1E69 -> FormKC 1E69 True
            1E69 -> FormKD 0073 0323 0307 False
            0073 0323 0307 -> FormC 1E69 False
            0073 0323 0307 -> FormD 0073 0323 0307 True
            0073 0323 0307 -> FormKC 1E69 False
            0073 0323 0307 -> FormKD 0073 0323 0307 True
            0073 0307 0323 -> FormC 1E69 False
            0073 0307 0323 -> FormD 0073 0323 0307 False
            0073 0307 0323 -> FormKC 1E69 False
            0073 0307 0323 -> FormKD 0073 0323 0307 False
            1E0B 0323 -> FormC 1E0D 0307 False
            1E0B 0323 -> FormD 0064 0323 0307 False
            1E0B 0323 -> FormKC 1E0D 0307 False
            1E0B 0323 -> FormKD 0064 0323 0307 False
            212B -> FormC 00C5 False
            212B -> FormD 0041 030A False
            212B -> FormKC 00C5 False
            212B -> FormKD 0041 030A False
            FB01 -> FormC FB01 True
            FB01 -> FormD FB01 True
            FB01 -> FormKC 0066 0069 False
            FB01 -> FormKD 0066 0069 False
            FF21 FF22 -> FormC FF21 FF22 True
            FF21 FF22 -> FormD FF21 FF22 True
            FF21 FF22 -> FormKC 0041 0042 False
            FF21 FF22 -> FormKD 0041 0042 False
            AC00 AC01 D7A3 -> FormC AC00 AC01 D7A3 True
            AC00 AC01 D7A3 -> FormD 1100 1161 1100 1161 11A8 1112 1175 11C2 False
            AC00 AC01 D7A3 -> FormKC AC00 AC01 D7A3 True
            AC00 AC01 D7A3 -> FormKD 1100 1161 1100 1161 11A8 1112 1175 11C2 False
            1100 1161 11A8 -> FormC AC01 False
            1100 1161 11A8 -> FormD 1100 1161 11A8 True
            1100 1161 11A8 -> FormKC AC01 False
            1100 1161 11A8 -> FormKD 1100 1161 11A8 True
            0958 -> FormC 0915 093C False
            0958 -> FormD 0915 093C False
            0958 -> FormKC 0915 093C False
            0958 -> FormKD 0915 093C False
            2126 -> FormC 03A9 False
            2126 -> FormD 03A9 False
            2126 -> FormKC 03A9 False
            2126 -> FormKD 03A9 False
            00BD -> FormC 00BD True
            00BD -> FormD 00BD True
            00BD -> FormKC 0031 2044 0032 False
            00BD -> FormKD 0031 2044 0032 False
            3392 -> FormC 3392 True
            3392 -> FormD 3392 True
            3392 -> FormKC 004D 0048 007A False
            3392 -> FormKD 004D 0048 007A False
            0061 0315 0300 05AE 0300 0062 -> FormC 00E0 05AE 0300 0315 0062 False
            0061 0315 0300 05AE 0300 0062 -> FormD 0061 05AE 0300 0300 0315 0062 False
            0061 0315 0300 05AE 0300 0062 -> FormKC 00E0 05AE 0300 0315 0062 False
            0061 0315 0300 05AE 0300 0062 -> FormKD 0061 05AE 0300 0300 0315 0062 False
            D834 DD5E -> FormC D834 DD57 D834 DD65 False
            D834 DD5E -> FormD D834 DD57 D834 DD65 False
            D834 DD5E -> FormKC D834 DD57 D834 DD65 False
            D834 DD5E -> FormKD D834 DD57 D834 DD65 False
            D87E DC00 -> FormC 4E3D False
            D87E DC00 -> FormD 4E3D False
            D87E DC00 -> FormKC 4E3D False
            D87E DC00 -> FormKD 4E3D False
            0F73 -> FormC 0F71 0F72 False
            0F73 -> FormD 0F71 0F72 False
            0F73 -> FormKC 0F71 0F72 False
            0F73 -> FormKD 0F71 0F72 False
            1EA4 0078 0323 -> FormC 1EA4 0078 0323 True
            1EA4 0078 0323 -> FormD 0041 0302 0301 0078 0323 False
            1EA4 0078 0323 -> FormKC 1EA4 0078 0323 True
            1EA4 0078 0323 -> FormKD 0041 0302 0301 0078 0323 False
            03D3 03D4 -> FormC 03D3 03D4 True
            03D3 03D4 -> FormD 03D2 0301 03D2 0308 False
            03D3 03D4 -> FormKC 038E 03AB False
            03D3 03D4 -> FormKD 03A5 0301 03A5 0308 False
            2460 00B2 -> FormC 2460 00B2 True
            2460 00B2 -> FormD 2460 00B2 True
            2460 00B2 -> FormKC 0031 0032 False
            2460 00B2 -> FormKD 0031 0032 False
            0344 -> FormC 0308 0301 False
            0344 -> FormD 0308 0301 False
            0344 -> FormKC 0308 0301 False
            0344 -> FormKD 0308 0301 False
            0056 0069 1EC7 0074 0020 004E 0061 006D -> FormC 0056 0069 1EC7 0074 0020 004E 0061 006D True
            0056 0069 1EC7 0074 0020 004E 0061 006D -> FormD 0056 0069 0065 0323 0302 0074 0020 004E 0061 006D False
            0056 0069 1EC7 0074 0020 004E 0061 006D -> FormKC 0056 0069 1EC7 0074 0020 004E 0061 006D True
            0056 0069 1EC7 0074 0020 004E 0061 006D -> FormKD 0056 0069 0065 0323 0302 0074 0020 004E 0061 006D False
            304C 3099 -> FormC 304C 3099 True
            304C 3099 -> FormD 304B 3099 3099 False
            304C 3099 -> FormKC 304C 3099 True
            304C 3099 -> FormKD 304B 3099 3099 False
            ArgumentException
            -1108289475
            xn--bcher-kva.example 0062 00FC 0063 0068 0065 0072 002E 0065 0078 0061 006D 0070 006C 0065
            """);
        Printed.Compare("generated patterns", Patterns.P.Body, """
            gen: 05
            gen2: a|bc|def
            gen3: (?<y>\d{4})-(?<m>\d\d) IgnoreCase 0,y,m
            vm: 76
            ism: True
            lock: True
            ll: 6
            alt: 1False5
            split: [a][bb][][c]
            spe: 6
            lines: <a><b><c>
            runes: 97 128512 98 104 233
            sort: 123
            par: False 50
            """);
        Printed.Compare("dates with offsets", Offsets.Passage.Body, """
            07/01/2025 12:30:15 +05:30
            2025-07-01T07:00:15.2500000Z
            2025-07-01T12:30:15.2500000
            05:30:00
            330
            07/01/2025 03:00:15 -04:00
            07/01/2025 07:00:15 +00:00
            2025-07-01T12:30:15.2500000+05:30
            2025-07-01 07:00:15Z
            Tue, 01 Jul 2025 07:00:15 GMT
            2025-07-01 12:30:15 +05:30
            2025-07-01T12:30:15
            +05:30 +5 +05
            01/02/2025 03:04:05 +07:00
            2025-01-02T06:34:05.0000000Z
            01/02/2025 03:04:05 +00:00
            01/02/2025 03:04:00 +00:00
            01/01/2025 20:04:05 +00:00
            False
            01/02/2025 00:00:00 +02:00
            False
            True
            False
            -1
            1.00:00:00
            03/01/2026 12:30:15 +05:30
            07/01/2024 14:00:15 +05:30
            12:30:15.2500000
            07/01/2025 00:00:00
            Tuesday 182 0
            11/14/2023 22:13:20 +00:00
            1969-12-31T23:59:59.9950000+00:00
            1751353215250
            01/01/0001 00:00:00 +00:00
            12/31/9999 23:59:59 +00:00
            01/01/1970 00:00:00 +00:00
            01/01/0001 00:00:00 +00:00
            ArgumentOutOfRangeException: Offset must be within plus or minus 14 hours. (Parameter 'offset')
            ArgumentException: Offset must be specified in whole minutes. (Parameter 'offset')
            ArgumentException: The UTC Offset for Utc DateTime instances must be 0. (Parameter 'offset')
            ArgumentOutOfRangeException: Valid values are between -62135596800 and 253402300799, inclusive. (Parameter 'seconds')
            Actual value was 9223372036854775807.
            ArgumentOutOfRangeException: The UTC time represented when the offset is applied must be between year 0 and 10,000. (Parameter 'offset')
            07/01/2025 12:30:15 +05:30
            12:30|              07/01/2025 12:30:15 +05:30
            True
            01.07.2025
            1
            05/05/2025 00:00:00 +00:00
            True
            True2025-07-01T12:30:15.2500000+05:30
            07/01/2025 12:30 05:30:00
            x5y05:30:00
            """);
        Printed.Compare("time zones", Zones.Passage.Body, """
            07:00:00 False
            2025-01-15T12:00:00 07:00:00 False False False 2025-01-15T05:00:00 | 2025-01-15T19:00:00 07:00:00
            2025-03-09T02:30:00 07:00:00 False False False 2025-03-08T19:30:00 | 2025-03-09T09:30:00 07:00:00
            2025-03-30T02:30:00 07:00:00 False False False 2025-03-29T19:30:00 | 2025-03-30T09:30:00 07:00:00
            2025-07-01T00:00:00 07:00:00 False False False 2025-06-30T17:00:00 | 2025-07-01T07:00:00 07:00:00
            2025-10-26T02:30:00 07:00:00 False False False 2025-10-25T19:30:00 | 2025-10-26T09:30:00 07:00:00
            2025-11-02T01:30:00 07:00:00 False False False 2025-11-01T18:30:00 | 2025-11-02T08:30:00 07:00:00
            2025-04-06T02:30:00 07:00:00 False False False 2025-04-05T19:30:00 | 2025-04-06T09:30:00 07:00:00
            2025-10-05T02:15:00 07:00:00 False False False 2025-10-04T19:15:00 | 2025-10-05T09:15:00 07:00:00
            -05:00:00 True
            2025-01-15T12:00:00 -05:00:00 False False False 2025-01-15T17:00:00 | 2025-01-15T07:00:00 -05:00:00
            2025-03-09T02:30:00 -05:00:00 False False True The supplied DateTime represents an invalid time.  For example, when the clock is adjusted forward, any time in the period that is skipped is invalid. (Parameter 'dateTime') | 2025-03-08T21:30:00 -05:00:00
            2025-03-30T02:30:00 -04:00:00 True False False 2025-03-30T06:30:00 | 2025-03-29T22:30:00 -04:00:00
            2025-07-01T00:00:00 -04:00:00 True False False 2025-07-01T04:00:00 | 2025-06-30T20:00:00 -04:00:00
            2025-10-26T02:30:00 -04:00:00 True False False 2025-10-26T06:30:00 | 2025-10-25T22:30:00 -04:00:00
            2025-11-02T01:30:00 -05:00:00 False True False 2025-11-02T06:30:00 | 2025-11-01T21:30:00 -04:00:00
            -05:00:00,-04:00:00
            2025-04-06T02:30:00 -04:00:00 True False False 2025-04-06T06:30:00 | 2025-04-05T22:30:00 -04:00:00
            2025-10-05T02:15:00 -04:00:00 True False False 2025-10-05T06:15:00 | 2025-10-04T22:15:00 -04:00:00
            01:00:00 True
            2025-01-15T12:00:00 01:00:00 False False False 2025-01-15T11:00:00 | 2025-01-15T13:00:00 01:00:00
            2025-03-09T02:30:00 01:00:00 False False False 2025-03-09T01:30:00 | 2025-03-09T03:30:00 01:00:00
            2025-03-30T02:30:00 01:00:00 False False True The supplied DateTime represents an invalid time.  For example, when the clock is adjusted forward, any time in the period that is skipped is invalid. (Parameter 'dateTime') | 2025-03-30T04:30:00 02:00:00
            2025-07-01T00:00:00 02:00:00 True False False 2025-06-30T22:00:00 | 2025-07-01T02:00:00 02:00:00
            2025-10-26T02:30:00 01:00:00 False True False 2025-10-26T01:30:00 | 2025-10-26T03:30:00 01:00:00
            01:00:00,02:00:00
            2025-11-02T01:30:00 01:00:00 False False False 2025-11-02T00:30:00 | 2025-11-02T02:30:00 01:00:00
            2025-04-06T02:30:00 02:00:00 True False False 2025-04-06T00:30:00 | 2025-04-06T04:30:00 02:00:00
            2025-10-05T02:15:00 02:00:00 True False False 2025-10-05T00:15:00 | 2025-10-05T04:15:00 02:00:00
            10:00:00 True
            2025-01-15T12:00:00 11:00:00 True False False 2025-01-15T01:00:00 | 2025-01-15T23:00:00 11:00:00
            2025-03-09T02:30:00 11:00:00 True False False 2025-03-08T15:30:00 | 2025-03-09T13:30:00 11:00:00
            2025-03-30T02:30:00 11:00:00 True False False 2025-03-29T15:30:00 | 2025-03-30T13:30:00 11:00:00
            2025-07-01T00:00:00 10:00:00 False False False 2025-06-30T14:00:00 | 2025-07-01T10:00:00 10:00:00
            2025-10-26T02:30:00 11:00:00 True False False 2025-10-25T15:30:00 | 2025-10-26T13:30:00 11:00:00
            2025-11-02T01:30:00 11:00:00 True False False 2025-11-01T14:30:00 | 2025-11-02T12:30:00 11:00:00
            2025-04-06T02:30:00 10:00:00 False True False 2025-04-05T16:30:00 | 2025-04-06T12:30:00 10:00:00
            10:00:00,11:00:00
            2025-10-05T02:15:00 10:00:00 False False True The supplied DateTime represents an invalid time.  For example, when the clock is adjusted forward, any time in the period that is skipped is invalid. (Parameter 'dateTime') | 2025-10-05T13:15:00 11:00:00
            00:00:00 True
            2025-01-15T12:00:00 00:00:00 False False False 2025-01-15T12:00:00 | 2025-01-15T12:00:00 00:00:00
            2025-03-09T02:30:00 00:00:00 False False False 2025-03-09T02:30:00 | 2025-03-09T02:30:00 00:00:00
            2025-03-30T02:30:00 01:00:00 True False False 2025-03-30T01:30:00 | 2025-03-30T03:30:00 01:00:00
            2025-07-01T00:00:00 01:00:00 True False False 2025-06-30T23:00:00 | 2025-07-01T01:00:00 01:00:00
            2025-10-26T02:30:00 00:00:00 False False False 2025-10-26T02:30:00 | 2025-10-26T02:30:00 00:00:00
            2025-11-02T01:30:00 00:00:00 False False False 2025-11-02T01:30:00 | 2025-11-02T01:30:00 00:00:00
            2025-04-06T02:30:00 01:00:00 True False False 2025-04-06T01:30:00 | 2025-04-06T03:30:00 01:00:00
            2025-10-05T02:15:00 01:00:00 True False False 2025-10-05T01:15:00 | 2025-10-05T03:15:00 01:00:00
            09:00:00 False
            2025-01-15T12:00:00 09:00:00 False False False 2025-01-15T03:00:00 | 2025-01-15T21:00:00 09:00:00
            2025-03-09T02:30:00 09:00:00 False False False 2025-03-08T17:30:00 | 2025-03-09T11:30:00 09:00:00
            2025-03-30T02:30:00 09:00:00 False False False 2025-03-29T17:30:00 | 2025-03-30T11:30:00 09:00:00
            2025-07-01T00:00:00 09:00:00 False False False 2025-06-30T15:00:00 | 2025-07-01T09:00:00 09:00:00
            2025-10-26T02:30:00 09:00:00 False False False 2025-10-25T17:30:00 | 2025-10-26T11:30:00 09:00:00
            2025-11-02T01:30:00 09:00:00 False False False 2025-11-01T16:30:00 | 2025-11-02T10:30:00 09:00:00
            2025-04-06T02:30:00 09:00:00 False False False 2025-04-05T17:30:00 | 2025-04-06T11:30:00 09:00:00
            2025-10-05T02:15:00 09:00:00 False False False 2025-10-04T17:15:00 | 2025-10-05T11:15:00 09:00:00
            05:30:00 False True
            05:00:00 False False
            05:00:00 True False
            disp day 1 True
            2025-06-30T20:00:00.0000000-04:00
            none
            TrueAsia/TokyoTrueSE Asia Standard Time
            """);
        Printed.Compare("calendars", Calendars.P.Body, """
            2026
            0
            2027-03-24
            52
            """);
        Printed.Compare("small things", Small.Passage.Body, """
            Obj|Cannot access a disposed object./Object name: 'Obj'.
            Obj|gone/Object name: 'Obj'.
            []msgin
            System.Exception
            System.Int32
            A=0 Byte A True
            B=5 Byte B True
            I=4 False
            S=s False
            N=null False
            Q=5 False
            D=1.5 False
            H=x False
            L=5 False
            T=True False
            Sunday0 Monday1 Tuesday2 Wednesday3 Thursday4 Friday5 Saturday6
            00:00:00 False 00:00:00
            True
            True True
            True True
            """);
        Printed.Compare("encodings of one's own", Encodings.Passage.Body, """
            1 False geser3 100,101,102 kebun EncoderReplacementFallback DecoderReplacementFallback
            65000 False geser3 100,101,102 kebun EncoderReplacementFallback DecoderReplacementFallback
            0 False geser3 100,101,102 kebun EncoderReplacementFallback DecoderReplacementFallback
            1252 False geser9 106,107,108 kebun EncoderExceptionFallback DecoderReplacementFallback
            65001 7 Loud 0 héé€ utf-8
            65001 3
            DecoderFallbackException
            False True 65001 28591 utf-16BE
            """);
        Printed.Compare("spans and errors", Spans.P.Body, """
            a 1
            b True
            c 1
            d 5
            e 532
            """);
    }
}

namespace Plain
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Collections.Frozen;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Threading.Channels;
    using System.Threading;
    using System.Numerics;

    static class Passage
    {
        static async Task Body()
        {
            Printed.Say(ParallelEnumerable.Range(1, 1000).Where(x => x % 3 == 0).Select(x => (long)x * x).Sum()); Printed.Say(string.Join(",", Enumerable.Range(1, 20).AsParallel().AsOrdered().WithDegreeOfParallelism(3).Where(x => x % 2 == 0).Select(x => x * 10)));
            Printed.Say(Enumerable.Range(1, 100).AsParallel().Aggregate(0, (a, b) => a + b, (a, b) => a + b, a => a)); Printed.Say(string.Join(" ", new[] { "b", "a", "c", "a" }.AsParallel().GroupBy(x => x).OrderBy(g => g.Key).Select(g => g.Key + g.Count())));
            try { Enumerable.Range(0, 5).AsParallel().Select(x => 1 / x).ToArray(); } catch (AggregateException e) { Printed.Say(e.InnerExceptions[0].GetType().Name); }
            var nv = new NameValueCollection { { "a", "1" }, { "a", "2" }, { "b", "3" } }; Printed.Say(nv["a"] + " " + nv.Count + " " + string.Join("|", nv.GetValues("a")) + " " + nv.GetKey(1)); var od = new OrderedDictionary { { "z", 1 }, { "a", 2 } }; od.Insert(0, "q", 0); Printed.Say(string.Join(",", od.Keys.Cast<string>()) + od[1]); var sd = new StringDictionary { ["K"] = "v" }; Printed.Say(sd["k"] + sd.ContainsKey("K")); var sc = new StringCollection { "x", "y" }; Printed.Say(sc.Count + sc[1]); var bv = new BitVector32(0); bv[1] = true; bv[4] = true; Printed.Say(bv.Data + " " + bv); var hd = new HybridDictionary { ["a"] = 1 }; Printed.Say(hd.Count); var ld = new ListDictionary { ["a"] = 1 }; Printed.Say(ld["a"]);
            var fd = new Dictionary<string, int> { ["one"] = 1, ["two"] = 2 }.ToFrozenDictionary(); Printed.Say(fd["two"] + " " + fd.ContainsKey("x") + " " + fd.Count); var fs = new[] { 1, 2, 3 }.ToFrozenSet(); Printed.Say(fs.Contains(2) + " " + fs.Contains(9)); var od2 = new OrderedDictionary<string, int> { ["b"] = 1, ["a"] = 2 }; Printed.Say(od2.GetAt(0).Key + od2.IndexOf("a"));
            var q = new Queue(); q.Enqueue(1); q.Enqueue("b"); Printed.Say(q.Dequeue() + " " + q.Count); var st = new Stack(); st.Push(1); st.Push(2); Printed.Say(st.Pop()); var sl = new SortedList { ["b"] = 1, ["a"] = 2 }; Printed.Say(sl.GetKey(0) + " " + sl.IndexOfKey("b")); Printed.Say(new CaseInsensitiveComparer().Compare("A", "a"));
            var c = new Complex(3, 4); Printed.Say(c.Magnitude + " " + c * c + " " + Complex.Sqrt(-1) + " " + Complex.Pow(c, 2)); Printed.Say(System.Web.HttpUtility.HtmlEncode("<a&b>\"'") + System.Web.HttpUtility.UrlEncode("a b&c=é") + System.Web.HttpUtility.ParseQueryString("?a=1&b=2%20x")["b"] + System.Net.WebUtility.HtmlDecode("&lt;&#233;&amp;"));
            await foreach (var x in Gen().Where(x => x % 2 == 1).Select(x => x * 2)) Printed.Put(x + " "); Printed.Say(await Gen().SumAsync()); async IAsyncEnumerable<int> Gen() { for (int i = 0; i < 6; i++) { await Task.Yield(); yield return i; } }
        }
        internal static void Run() => Body().GetAwaiter().GetResult();
    }
}

namespace Searching
{
    using System;
    using System.Buffers;
    using System.Globalization;

    static class P
    {
        static void T(string name, Action a) { try { a(); } catch (Exception e) { for (var x = e; x != null; x = x.InnerException) Printed.Say(name + " " + x.GetType().Name + ": " + x.Message + "\n" + x.StackTrace); } }
        internal static void Body()
        {
            T("sv", () => { var v = SearchValues.Create("aeiou"); Printed.Say("hello".AsSpan().IndexOfAny(v) + " " + v.Contains('e') + " " + "hello".AsSpan().ContainsAny(v) + " " + "aeixu".AsSpan().IndexOfAnyExcept(v) + " " + "hello".AsSpan().LastIndexOfAny(v)); });
            T("sv2", () => { var v = SearchValues.Create("\u0100\u0200xyz!"); Printed.Say("abc\u0200".AsSpan().IndexOfAny(v)); });
            T("svb", () => { var v = SearchValues.Create(new byte[] { 1, 2, 3 }); Printed.Say(new byte[] { 9, 8, 3 }.AsSpan().IndexOfAny(v)); });
            T("svs", () => { var v = SearchValues.Create(new[] { "cat", "dog" }, StringComparison.OrdinalIgnoreCase); Printed.Say("a big DOG".AsSpan().IndexOfAny(v)); });
            T("i128", () => { Int128 a = Int128.MaxValue; UInt128 b = 5; Printed.Say(a + " " + (a - 1) / 3 + " " + b * b + " " + Int128.Parse("-170141183460469231731687303715884105728") + " " + (long)(Int128)77 + " " + a.ToString("X") + " " + ((UInt128)1 << 100)); });
            T("half", () => { Half h = (Half)1.5; Printed.Say(h + " " + (h + h) + " " + (double)h + " " + Half.MaxValue + " " + Half.Parse("2.25", CultureInfo.InvariantCulture) + " " + BitConverter.HalfToInt16Bits(h) + " " + Half.IsNaN(Half.NaN)); });
            T("cal", () => { var c = new HijriCalendar(); var d = new DateTime(2026, 12, 24); Printed.Say(c.GetYear(d) + " " + c.GetMonth(d) + " " + c.GetDayOfMonth(d)); var g = new GregorianCalendar(); Printed.Say(g.GetWeekOfYear(d, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday) + " " + g.AddMonths(d, 3).ToString("yyyy-MM-dd")); });
            T("utf8", () => { var b = new byte[40]; System.Buffers.Text.Utf8Formatter.TryFormat(12345.5m, b, out int n); Printed.Say(System.Text.Encoding.ASCII.GetString(b, 0, n)); System.Buffers.Text.Utf8Parser.TryParse("987,x"u8, out int v, out int used); Printed.Say(v + " " + used); });
        }
    }
}

namespace Cultures
{
    using System;
    using System.Globalization;
    using System.Collections;
    using System.Text;
    using System.Text.Unicode;
    using System.Net;
    using System.Buffers;

    static class Passage
    {
        internal static void Body()
        {
            var ci = CultureInfo.InvariantCulture.CompareInfo;
            Printed.Say(ci.Compare("a", "b") < 0); Printed.Say(ci.Compare("resume", "r\u00e9sum\u00e9", CompareOptions.IgnoreNonSpace)); Printed.Say(ci.Compare("co-op", "coop", CompareOptions.IgnoreSymbols));
            Printed.Say(ci.IndexOf("Hello World", "WORLD", CompareOptions.IgnoreCase) + " " + ci.LastIndexOf("abcabc", "bc") + " " + ci.IsPrefix("Stra\u00dfe", "STR", CompareOptions.IgnoreCase) + " " + ci.IsSuffix("abc", "BC", CompareOptions.OrdinalIgnoreCase));
            Printed.Say(ci.IndexOf("x\u00e9y", "e", CompareOptions.IgnoreNonSpace) + " " + ci.LastIndexOf("abc", "c", 1) + " " + ci.LastIndexOf("abcabc", 'a', 4, 3));
            var k1 = ci.GetSortKey("abc", CompareOptions.IgnoreCase); var k2 = ci.GetSortKey("ABC", CompareOptions.IgnoreCase); Printed.Say(SortKey.Compare(k1, k2) + " " + k1.Equals(k2) + " " + k1.OriginalString);
            try { ci.IndexOf("a", "b", 5); } catch (Exception e) { Printed.Say(e.Message); } try { ci.Compare("a", "b", (CompareOptions)0x7000); } catch (Exception e) { Printed.Say(e.Message); }
            Printed.Say(CompareInfo.GetCompareInfo("en-US").Name + CompareInfo.GetCompareInfo(1033).LCID);
            var al = new ArrayList { 3, 1, 2, "x" }; al.RemoveAt(3); al.Sort(); al.AddRange(new[] { 9, 8 }); al.Reverse(1, 3); P(al); al.SetRange(0, new object[] { 7, 7 }); P(al);
            var ro = ArrayList.ReadOnly(al); try { ro.Add(1); } catch (NotSupportedException e) { Printed.Say(e.Message); } var fx = ArrayList.FixedSize(al); fx[0] = 5; try { fx.Add(1); } catch (NotSupportedException e) { Printed.Say(e.Message); } P(al);
            var rg = al.GetRange(1, 2); rg[0] = 100; P(al); P(rg); rg.Sort(); P(al); Printed.Say(al.BinarySearch(0, 2, 5, null) + " " + al.IndexOf(8) + " " + al.LastIndexOf(5) + " " + al.IsSynchronized + ArrayList.Synchronized(al).IsSynchronized);
            var ad = ArrayList.Adapter(new System.Collections.Generic.List<string> { "z", "a" }); ad.Sort(); P(ad); try { al[99] = 1; } catch (Exception e) { Printed.Say(e.Message); } try { al.RemoveRange(1, 99); } catch (Exception e) { Printed.Say(e.Message); }
            void P(IEnumerable e) { foreach (object o in e) Printed.Put(o + ","); Printed.Say(); }
            Span<byte> buf = stackalloc byte[64]; Printed.Say(Utf8.TryWrite(buf, $"n={5:D3} \u00e9 {"s",4}", out int n) + " " + Encoding.UTF8.GetString(buf[..n]));
            Printed.Say(new DateOnly(2025, 2, 3).TryFormat(buf, out n, "yyyy-MM-dd", CultureInfo.InvariantCulture) + Encoding.UTF8.GetString(buf[..n])); Span<char> cb = stackalloc char[40]; Printed.Say(new TimeOnly(1, 2, 3).TryFormat(cb, out n, "HH:mm:ss", null) + cb[..n].ToString());
            Printed.Say(Rune.DecodeFromUtf8(new byte[] { 0xC3, 0xA9, 65 }, out var ru, out int used) + " " + ru + used + " " + Rune.DecodeLastFromUtf8(new byte[] { 65, 0xC3, 0xA9 }, out ru, out used) + ru + used + Rune.DecodeLastFromUtf16("ab\ud83d\ude00", out ru, out used) + ru + used + Rune.GetUnicodeCategory(ru));
            Printed.Say(IPAddress.Parse("10.0.0.1".AsSpan()) + " " + new IPAddress(new byte[] { 1, 2, 3, 4 }.AsSpan()) + " " + IPAddress.Parse("10.0.0.1").TryWriteBytes(buf, out n) + n + IPNetwork.Parse("10.1.0.0/16").Contains(IPAddress.Parse("10.1.2.3")) + IPNetwork.Parse("10.1.0.0/16"));
            Printed.Say(Version.Parse("1.2.3".AsSpan()) + " " + Version.TryParse("x".AsSpan(), out _) + new Version(1, 2).TryFormat(cb, out n) + n + (UInt128.TryParse("12"u8, null, out var u) ? u : 0) + Half.Parse("1.5"u8, CultureInfo.InvariantCulture));
            var seg = new ArraySegment<int>(new[] { 1, 2, 3, 4 }, 1, 2); foreach (var x in seg) Printed.Put(x); ArraySegment<int>.Enumerator en = seg.GetEnumerator(); en.MoveNext(); Printed.Say(" " + en.Current);
        }
    }
}

namespace Normal
{
    using System;
    using System.Text;
    using System.Globalization;

    static class Passage
    {
        internal static void Body()
        {
            string H(string s) { var b = new StringBuilder(); foreach (char c in s) b.Append(((int)c).ToString("X4")).Append(' '); return b.ToString(); }
            string[] all = { "", "abc", "\u00e9", "e\u0301", "\u1e69", "s\u0323\u0307", "s\u0307\u0323", "\u1e0b\u0323", "\u212b", "\ufb01", "\uff21\uff22", "\uac00\uac01\ud7a3", "\u1100\u1161\u11a8", "\u0958", "\u2126", "\u00bd", "\u3392", "a\u0315\u0300\u05ae\u0300\u0062", "\ud834\udd5e", "\ud87e\udc00", "\u0f73", "\u1ea4x\u0323", "\u03d3\u03d4", "\u2460\u00b2", "\u0344", "Vi\u1ec7t Nam", "\u304c\u3099" };
            foreach (var s in all) foreach (var f in new[] { NormalizationForm.FormC, NormalizationForm.FormD, NormalizationForm.FormKC, NormalizationForm.FormKD }) Printed.Say(H(s) + "-> " + f + " " + H(s.Normalize(f)) + s.IsNormalized(f));
            try { "\ud800".Normalize(); } catch (ArgumentException e) { Printed.Say(e.GetType().Name); }
            int sum = 0; for (int c = 0xA0; c < 0xFFFE; c++) { if (!(c < 0x250 || c is >= 0x1E00 and < 0x2000 or >= 0x3300 and < 0x3400 or >= 0xAC00 and < 0xD7A4 or >= 0xFB00 and < 0xFB07) || CharUnicodeInfo.GetUnicodeCategory((char)c) == UnicodeCategory.OtherNotAssigned) continue; string s = ((char)c).ToString(); foreach (char x in s.Normalize(NormalizationForm.FormKD)) sum = sum * 31 + x; foreach (char x in s.Normalize(NormalizationForm.FormD)) sum = sum * 31 + x; }
            Printed.Say(sum);
            var idn = new IdnMapping(); Printed.Say(idn.GetAscii("b\u00fccher.example") + " " + H(idn.GetUnicode("xn--bcher-kva.example")));
        }
    }
}

namespace Patterns
{
    using System;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Linq;
    using System.Collections.Generic;

    static partial class P {
      [GeneratedRegex(@"(?<y>\d{4})-(?<m>\d\d)", RegexOptions.IgnoreCase)] private static partial Regex Dates();
      [GeneratedRegex(@"\b\w+\b")] private static partial Regex Words { get; }
      static void T(string n, Func<object> f) { try { Printed.Say(n + ": " + f()); } catch (Exception e) { Printed.Say(n + " ! " + e.GetType().Name + ": " + e.Message); } }
      static readonly Lock gate = new();
      internal static void Body() {
        T("gen", () => Dates().Match("on 2024-05 and").Groups["m"].Value);
        T("gen2", () => string.Join("|", Words.Matches("a bc def").Select(m => m.Value)));
        T("gen3", () => Dates().ToString() + " " + Dates().Options + " " + string.Join(",", Dates().GetGroupNames()));
        T("vm", () => { int n = 0; foreach (var m in Words.EnumerateMatches("a bc def")) n += m.Index * 10 + m.Length; return n; });
        T("ism", () => Words.IsMatch("abc".AsSpan()));
        T("lock", () => { lock (gate) { return gate.IsHeldByCurrentThread; } });
        T("ll", () => { var l = new LinkedList<int>(new[] { 1, 2, 3 }); int s = 0; foreach (var x in l) s += x; return s; });
        T("alt", () => { var d = new Dictionary<string, int> { ["ab"] = 1 }; var a = d.GetAlternateLookup<ReadOnlySpan<char>>(); a["cd".AsSpan()] = 5; return a["ab".AsSpan()] + a.ContainsKey("zz") .ToString() + d["cd"]; });
        T("split", () => { var s = "a,bb,,c".AsSpan(); string r = ""; foreach (Range g in s.Split(',')) r += "[" + s[g].ToString() + "]"; return r; });
        T("spe", () => { ReadOnlySpan<int> s = [1, 2, 3]; int t = 0; var e = s.GetEnumerator(); while (e.MoveNext()) t += e.Current; return t; });
        T("lines", () => { string r = ""; foreach (var l in "a\nb\r\nc".AsSpan().EnumerateLines()) r += "<" + l.ToString() + ">"; return r; });
        T("runes", () => { string r = ""; foreach (var l in "a\U0001F600b".AsSpan().EnumerateRunes()) r += l.Value + " "; foreach (var l in "hé".EnumerateRunes()) r += l.Value + " "; return r; });
        T("sort", () => { Span<int> s = stackalloc int[] { 3, 1, 2 }; s.Sort(); return s[0] + "" + s[1] + s[2]; });
        T("par", () => { var r = System.Threading.Tasks.Parallel.For(0, 100, (i, s) => { if (i == 50) s.Break(); }); return r.IsCompleted + " " + r.LowestBreakIteration; });
      }
    }
}

namespace Offsets
{
    using System;
    using System.Globalization;
    using System.Text;

    static class Passage
    {
        internal static void Body()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var a = new DateTimeOffset(2025, 7, 1, 12, 30, 15, 250, TimeSpan.FromHours(5.5)); W(a); W(a.UtcDateTime.ToString("o")); W(a.DateTime.ToString("o")); W(a.Offset); W(a.TotalOffsetMinutes); W(a.ToOffset(TimeSpan.FromHours(-4))); W(a.ToUniversalTime()); W(a.ToString("o")); W(a.ToString("u")); W(a.ToString("r")); W(a.ToString("yyyy-MM-dd HH:mm:ss zzz")); W(a.ToString("s")); W(a.ToString("K z zz"));
            W(DateTimeOffset.Parse("2025-01-02T03:04:05+07:00")); W(DateTimeOffset.Parse("2025-01-02T03:04:05-03:30").UtcDateTime.ToString("o")); W(DateTimeOffset.Parse("2025-01-02T03:04:05Z")); W(DateTimeOffset.Parse("2025-01-02 03:04", null, DateTimeStyles.AssumeUniversal)); W(DateTimeOffset.Parse("2025-01-02T03:04:05+07:00", null, DateTimeStyles.AdjustToUniversal));
            W(DateTimeOffset.TryParse("nope", out _)); W(DateTimeOffset.ParseExact("20250102 +02:00", "yyyyMMdd zzz", null)); W(DateTimeOffset.TryParseExact("x", new[] { "d" }, null, DateTimeStyles.None, out _));
            W(a == a.ToUniversalTime()); W(a.EqualsExact(a.ToUniversalTime())); W(a.CompareTo(a.AddTicks(1))); W(a - a.AddDays(-1)); W(a.AddMonths(8)); W(a.AddYears(-1).AddHours(1.5)); W(a.TimeOfDay); W(a.Date); W(a.DayOfWeek + " " + a.DayOfYear + " " + a.Microsecond);
            W(DateTimeOffset.FromUnixTimeSeconds(1700000000)); W(DateTimeOffset.FromUnixTimeMilliseconds(-5).ToString("o")); W(a.ToUnixTimeMilliseconds()); W(DateTimeOffset.MinValue); W(DateTimeOffset.MaxValue); W(DateTimeOffset.UnixEpoch); W(default(DateTimeOffset));
            T(() => new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(15))); T(() => new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromSeconds(5))); T(() => new DateTimeOffset(DateTime.UtcNow, TimeSpan.FromHours(1))); T(() => DateTimeOffset.FromUnixTimeSeconds(long.MaxValue)); T(() => new DateTimeOffset(0, TimeSpan.FromHours(1)));
            object o = a; W(o); W($"{a:HH:mm}|{o,40}"); W(o.Equals(a)); IFormattable f = a; W(f.ToString("d", CultureInfo.GetCultureInfo("de-DE"))); W(((IComparable)a).CompareTo(null)); DateTimeOffset l = new DateTime(2025, 5, 5, 0, 0, 0, DateTimeKind.Utc); W(l); W(DateTimeOffset.Now.Offset == TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow)); Span<byte> b = stackalloc byte[40]; W(a.TryFormat(b, out int n, "o") + Encoding.UTF8.GetString(b[..n]));
            var (d, t, z) = a; W(d + " " + t + " " + z); W(string.Create(CultureInfo.InvariantCulture, stackalloc char[8], $"x{5}y{a.Offset}"));
            void W(object x) => Printed.Say(x); void T(Action x) { try { x(); Printed.Say("ran"); } catch (Exception e) { Printed.Say(e.GetType().Name + ": " + e.Message); } }
        }
    }
}

namespace Zones
{
    using System;
    using System.Globalization;
    using System.Collections;

    static class Passage
    {
        internal static void Body()
        {
            var ids = new[] { "SE Asia Standard Time", "Eastern Standard Time", "W. Europe Standard Time", "AUS Eastern Standard Time", "GMT Standard Time", "Tokyo Standard Time" };
            var times = new[] { new DateTime(2025,1,15,12,0,0), new DateTime(2025,3,9,2,30,0), new DateTime(2025,3,30,2,30,0), new DateTime(2025,7,1), new DateTime(2025,10,26,2,30,0), new DateTime(2025,11,2,1,30,0), new DateTime(2025,4,6,2,30,0), new DateTime(2025,10,5,2,15,0) };
            foreach (var id in ids) { var z = TimeZoneInfo.FindSystemTimeZoneById(id); Printed.Say(z.BaseUtcOffset + " " + z.SupportsDaylightSavingTime);
             foreach (var t in times) {
              string c; try { c = TimeZoneInfo.ConvertTimeToUtc(t, z).ToString("s"); } catch (ArgumentException e) { c = e.Message; }
              Printed.Say(t.ToString("s") + " " + z.GetUtcOffset(t) + " " + z.IsDaylightSavingTime(t) + " " + z.IsAmbiguousTime(t) + " " + z.IsInvalidTime(t) + " " + c + " | " + TimeZoneInfo.ConvertTimeFromUtc(t, z).ToString("s") + " " + z.GetUtcOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)));
              if (z.IsAmbiguousTime(t)) Printed.Say(string.Join(",", z.GetAmbiguousTimeOffsets(t)));
             } }
            var a = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0), 3, 2, DayOfWeek.Sunday); var b = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1,1,1,3,0,0), 10, 15);
            var r = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2000,1,1), new DateTime(2020,12,31), TimeSpan.FromMinutes(30), a, b);
            var cz = TimeZoneInfo.CreateCustomTimeZone("X/Y", TimeSpan.FromHours(5), "disp", "std", "day", new[] { r });
            foreach (var t in new[] { new DateTime(2010,5,1), new DateTime(2021,5,1), new DateTime(2010,10,15,2,45,0) }) Printed.Say(cz.GetUtcOffset(t) + " " + cz.IsAmbiguousTime(t) + " " + cz.IsDaylightSavingTime(t));
            Printed.Say(cz + " " + cz.DaylightName + " " + cz.GetAdjustmentRules().Length + " " + cz.Equals(TimeZoneInfo.CreateCustomTimeZone("x/y", TimeSpan.FromHours(5), "", "", "", new[] { r })));
            Printed.Say(TimeZoneInfo.ConvertTime(new DateTimeOffset(2025,7,1,0,0,0,TimeSpan.Zero), TimeZoneInfo.FindSystemTimeZoneById("America/New_York")).ToString("o"));
            try { TimeZoneInfo.FindSystemTimeZoneById("No/Where"); } catch (TimeZoneNotFoundException) { Printed.Say("none"); }
            Printed.Say(TimeZoneInfo.TryConvertWindowsIdToIanaId("Tokyo Standard Time", out var iana) + iana + TimeZoneInfo.TryConvertIanaIdToWindowsId("Asia/Jakarta", out var win) + win);
        }
    }
}

namespace Calendars
{
    using System;
    using System.Globalization;

    static class P { internal static void Body() { var g = new GregorianCalendar(); var d = new DateTime(2026,12,24); Printed.Say(g.GetYear(d)); Printed.Say(g.GetHour(d)); Printed.Say(g.AddMonths(d, 3).ToString("yyyy-MM-dd")); Printed.Say(g.GetWeekOfYear(d, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday)); } }
}

namespace Small
{
    using System;
    using System.Reflection;
    using System.Diagnostics;
    using System.Collections.Immutable;
    using System.Collections.Generic;

    static class Passage
    {
        internal static void Body()
        {
            var a = new ObjectDisposedException("Obj"); Printed.Say(a.ObjectName + "|" + a.Message.Replace("\r", "").Replace("\n", "/")); var b = new ObjectDisposedException("Obj", "gone"); Printed.Say(b.ObjectName + "|" + b.Message.Replace("\r", "").Replace("\n", "/")); var c = new ObjectDisposedException("msg", new Exception("in")); Printed.Say("[" + c.ObjectName + "]" + c.Message + c.InnerException.Message);
            try { ObjectDisposedException.ThrowIf(true, new Exception()); } catch (ObjectDisposedException e) { Printed.Say(e.ObjectName); } try { ObjectDisposedException.ThrowIf(true, typeof(int)); } catch (ObjectDisposedException e) { Printed.Say(e.ObjectName); }
            foreach (var f in typeof(E).GetFields(BindingFlags.Public | BindingFlags.Static)) Printed.Say(f.Name + "=" + f.GetRawConstantValue() + " " + f.GetRawConstantValue().GetType().Name + " " + f.GetValue(null) + " " + f.IsLiteral);
            foreach (var f in typeof(C).GetFields()) if (f.IsLiteral) Printed.Say(f.Name + "=" + (f.IsLiteral ? f.GetRawConstantValue() ?? "null" : "-") + " " + f.IsInitOnly);
            foreach (var f in typeof(DayOfWeek).GetFields(BindingFlags.Public | BindingFlags.Static)) Printed.Put(f.Name + f.GetRawConstantValue() + " "); Printed.Say();
            var sw = new Stopwatch(); Printed.Say(sw + " " + sw.IsRunning + " " + sw.Elapsed); var s = new Stopwatch(); s.Start(); s.Stop(); Printed.Say(s.ToString() == s.Elapsed.ToString());
            IReadOnlySet<int> r = ImmutableHashSet.Create(1, 2); Printed.Say(r.Contains(2) + " " + r.IsSubsetOf(new[] { 1, 2, 3 })); r = ImmutableSortedSet.Create(3, 1); Printed.Say(r.Overlaps(new[] { 1 }) + " " + r.SetEquals(new[] { 1, 3 }));
        }
    }

    enum E : byte { A, B = 5 } class C { public const int I = 4; public const string S = "s"; public const string N = null; public const E Q = E.B; public const double D = 1.5; public const char H = 'x'; public const long L = 5; public const bool T = true; public const decimal M = 1.5m; public static readonly int R = 2; }
}

namespace Encodings
{
    using System;
    using System.Text;

    static class Passage
    {
        internal static void Body()
        {
            foreach (var e in new[] { new My(1), new My(65000), new My(), new My(1252, true) })
            Printed.Say(e.CodePage + " " + e.IsSingleByte + " " + e.Info + " " + string.Join(",", e.GetBytes("abc")) + " " + e.GetString(e.GetBytes("kebun")) + " " + e.EncoderFallback.GetType().Name + " " + e.DecoderFallback.GetType().Name);
            var l = new Loud(); Printed.Say(l.CodePage + " " + l.N + " " + l.EncodingName + " " + l.GetPreamble().Length + " " + l.GetString(l.GetBytes("héé€")) + " " + l.WebName);
            var u = new UTF8Encoding(true, true); Printed.Say(u.CodePage + " " + u.GetPreamble().Length); try { u.GetString(new byte[] { 0xFF }); } catch (ArgumentException x) { Printed.Say(x.GetType().Name); }
            var cl = (Encoding)Encoding.UTF8.Clone(); cl.EncoderFallback = EncoderFallback.ExceptionFallback; Printed.Say(cl.IsReadOnly + " " + Encoding.UTF8.IsReadOnly + " " + cl.CodePage + " " + Encoding.Latin1.CodePage + " " + Encoding.GetEncoding(1201).WebName);
        }
    }

    class My : Encoding
    {
        int _shift = 3; string _name = "geser";
        public My(int n) : base(n) { }
        public My() { }
        public My(int n, bool x) : base(n, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback) { _shift = 9; }
        public string Info => _name + _shift;
        public override int GetByteCount(char[] c, int i, int n) => n;
        public override int GetBytes(char[] c, int i, int n, byte[] b, int j) { for (int k = 0; k < n; k++) b[j + k] = (byte)(c[i + k] + _shift); return n; }
        public override int GetCharCount(byte[] b, int i, int n) => n;
        public override int GetChars(byte[] b, int i, int n, char[] c, int j) { for (int k = 0; k < n; k++) c[j + k] = (char)(b[i + k] - _shift); return n; }
        public override int GetMaxByteCount(int n) => n; public override int GetMaxCharCount(int n) => n;
    }
    class Loud : UTF8Encoding { int _n = 7; public Loud() : base(false) { } public int N => _n; public override string EncodingName => "Loud"; }
}

namespace Spans
{
    using System;

    static class P
    {
        static void T(string n, Func<object> f) { try { Printed.Say(n + " " + f()); } catch (Exception e) { Printed.Say(n + " ! " + e); } }
        internal static void Body()
        {
            T("a", () => { ReadOnlySpan<int> s = new int[] { 1, 2, 3 }; var e = s.GetEnumerator(); return 1; });
            T("b", () => { ReadOnlySpan<int> s = new int[] { 1, 2, 3 }; var e = s.GetEnumerator(); return e.MoveNext(); });
            T("c", () => { ReadOnlySpan<int> s = new int[] { 1, 2, 3 }; var e = s.GetEnumerator(); e.MoveNext(); return e.Current; });
            T("d", () => { Span<int> s = new int[] { 1, 2, 3 }; var e = s.GetEnumerator(); e.MoveNext(); e.Current += 4; return s[0]; });
            T("e", () => { ReadOnlySpan<char> s = "hello"; var e = s.GetEnumerator(); int t = 0; while (e.MoveNext()) t += e.Current; return t; });
        }
    }
}

}
