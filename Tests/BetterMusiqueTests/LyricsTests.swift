import Testing
@testable import BetterMusique

@Suite("Parseur LRC")
struct LyricsTests {
    @Test func basicSynced() {
        let l = LyricsLoader.parse("[ar:Artiste Démo]\n[ti:Test]\n[00:01.00]Un\n[00:03.50]Deux\n[01:02.25]Trois", source: .lrcFile)
        #expect(l.isSynced)
        #expect(l.lines.map(\.text) == ["Un", "Deux", "Trois"])
        #expect(l.lines[2].time == 62.25)
    }

    @Test func multipleTimestampsAndOrder() {
        let l = LyricsLoader.parse("[00:10.00][00:30.00]Refrain\n[00:20.00]Couplet", source: .lrcFile)
        #expect(l.lines.map(\.text) == ["Refrain", "Couplet", "Refrain"])
    }

    @Test func stableOrderForSameTime() {
        let l = LyricsLoader.parse("[00:05.00]A\n[00:05.00]B\n[00:05.00]C", source: .lrcFile)
        #expect(l.lines.map(\.text) == ["A", "B", "C"])
    }

    @Test func offsetShiftsTimes() {
        let l = LyricsLoader.parse("[offset:+500]\n[00:02.00]X", source: .lrcFile)
        #expect(l.lines.first?.time == 1.5)
    }

    @Test func byteOrderMarkDoesNotBreakFirstLine() {
        let l = LyricsLoader.parse("\u{FEFF}[00:01.00]Premier\n[00:02.00]Second", source: .lrcFile)
        #expect(l.lines.map(\.text) == ["Premier", "Second"])
    }

    @Test func bracketsInPlainLyricsAreKept() {
        let l = LyricsLoader.parse("[Refrain : Artiste Démo]\nBla bla\n[ar:Quelqu'un]", source: .embedded)
        #expect(!l.isSynced)
        #expect(l.lines.map(\.text) == ["[Refrain : Artiste Démo]", "Bla bla"])
    }

    @Test func enhancedLRCWordStampsAreStripped() {
        let l = LyricsLoader.parse("[00:01.00]<00:01.00>Mot <00:01.50>par <00:02.00>mot", source: .lrcFile)
        #expect(l.lines.first?.text == "Mot par mot")
    }

    @Test func threePartTimestampAndCRLF() {
        let l = LyricsLoader.parse("[00:01:50]A\r\n[00:02.5]B\r\n", source: .lrcFile)
        #expect(l.lines.map(\.time) == [1.5, 2.5])
    }

    @Test func activeIndexBinarySearch() {
        let lines = LyricsLoader.parse("[00:01.00]A\n[00:05.00]B\n[00:09.00]C", source: .lrcFile).lines
        #expect(LyricsLoader.activeIndex(in: lines, at: 0.5) == nil)
        #expect(LyricsLoader.activeIndex(in: lines, at: 5) == 1)
        #expect(LyricsLoader.activeIndex(in: lines, at: 100) == 2)
    }

    @Test func emptyTextGivesNoLyrics() {
        #expect(LyricsLoader.parse("[ar:X]\n[ti:Y]\n", source: .lrcFile).lines.isEmpty)
    }
}
