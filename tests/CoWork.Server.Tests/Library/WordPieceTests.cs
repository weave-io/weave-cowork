namespace CoWork.Server.Tests.Library;

/// <summary>The embedding model's tokenizer (Library, slice 7), on a vocabulary of a few words: what an uncased BERT tokenizer does to text.</summary>
public class WordPieceTests
{
    // ids: [PAD] 0, [UNK] 1, [CLS] 2, [SEP] 3, the 4, seat 5, price 6, ##s 7, un 8, ##aff 9, ##able 10, € 11, ##12 12, cafe 13, "," 14, - 15, sign 16, off 17
    static WordPiece AVocabulary() => new(["[PAD]", "[UNK]", "[CLS]", "[SEP]", "the", "seat", "price", "##s", "un", "##aff", "##able", "€", "##12", "cafe", ",", "-", "sign", "off"]);

    [Fact]
    public void Encode_WordsTheVocabularyHasWhole_AreAnIdEachBetweenClsAndSep() =>
        Assert.Equal([2, 4, 5, 6, 3], AVocabulary().Encode("the seat price"));

    [Fact]
    public void Encode_AWordInPieces_IsItsLongestPiecesFromTheLeft() =>
        Assert.Equal([2, 8, 9, 10, 3], AVocabulary().Encode("unaffable"));

    [Fact]
    public void Encode_AWordWithAPartTheVocabularyLacks_IsUnknownAsAWhole() =>
        Assert.Equal([2, 1, 3], AVocabulary().Encode("unafraid"));

    [Fact]
    public void Encode_PunctuationMarks_AreWordsOfTheirOwn() =>
        Assert.Equal([2, 16, 15, 17, 14, 3], AVocabulary().Encode("sign-off,"));

    [Fact]
    public void Encode_ACurrencySign_StaysWithTheNumberAsItsFirstPiece() =>
        Assert.Equal([2, 11, 12, 3], AVocabulary().Encode("€12"));

    [Fact]
    public void Encode_CapitalsAndAccents_AreTakenOff() =>
        Assert.Equal([2, 13, 7, 3], AVocabulary().Encode("CAFÉs"));

    [Fact]
    public void Encode_ControlAndZeroWidthCharacters_AreDropped() =>
        Assert.Equal([2, 5, 6, 3], AVocabulary().Encode("se​at\u0007 price"));

    [Fact]
    public void Encode_MoreThanTheModelReads_IsCutToItsLengthWithSepLast() =>
        Assert.Equal([2, 4, 5, 3], AVocabulary().Encode("the seat price the seat price", maxTokens: 4));
}
