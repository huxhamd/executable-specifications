using System.Text.Json.Nodes;

namespace acceptance.Core.Drivers.UnitTests;

public class ContractObjectTests
{
    private sealed class Sample(JsonObject json) : ContractObject(json, "a sample")
    {
        public int Id => Value<int>("id");
        public string Title => Value<string>("title");
        public DateTimeOffset? Due => ValueOrNull<DateTimeOffset?>("due");
        public int WronglyNullable => ValueOrNull<int>("id");
    }

    private static Sample Read(string body) => ContractObject.Parse(body, json => new Sample(json));

    private static string Broken(Func<object?> read) =>
        Assert.Throws<ContractViolationException>(read).Message;

    [Fact]
    public void AFieldIsReadByItsExactWireName()
    {
        Assert.Equal(7, Read("""{ "id": 7 }""").Id);
    }

    [Fact]
    public void FieldsTheContractDoesNotListAreIgnored()
    {
        Assert.Equal(7, Read("""{ "id": 7, "colour": "blue" }""").Id);
    }

    [Fact]
    public void AMissingFieldBreaksTheContract()
    {
        Assert.Equal("Contract broken: a sample has no 'title'", Broken(() => Read("""{ "id": 7 }""").Title));
    }

    [Fact]
    public void AFieldInAnotherCaseIsMissing()
    {
        Assert.Equal("Contract broken: a sample has no 'id'", Broken(() => Read("""{ "Id": 7 }""").Id));
    }

    [Fact]
    public void ANullValueBreaksTheContract()
    {
        Assert.Equal("Contract broken: a sample's 'title' is null", Broken(() => Read("""{ "title": null }""").Title));
    }

    [Fact]
    public void AValueOfTheWrongTypeBreaksTheContract()
    {
        Assert.Equal("Contract broken: a sample's 'id' isn't of type Int32: \"7\"",
            Broken(() => Read("""{ "id": "7" }""").Id));
    }

    [Fact]
    public void ANullableFieldCanBeNull()
    {
        Assert.Null(Read("""{ "due": null }""").Due);
    }

    [Fact]
    public void ANullableFieldIsStillRequired()
    {
        Assert.Equal("Contract broken: a sample has no 'due'", Broken(() => Read("{}").Due));
    }

    [Fact]
    public void ANullableFieldNeedsANullableType()
    {
        Assert.Throws<InvalidOperationException>(() => Read("""{ "id": 7 }""").WronglyNullable);
    }

    [Fact]
    public void ABodyThatIsNotAnObjectBreaksTheContract()
    {
        Assert.Equal("Contract broken: expected a JSON object, got: [1]", Broken(() => Read("[1]")));
    }

    [Fact]
    public void AnArrayOfObjectsIsReadInOrder()
    {
        var samples = ContractObject.ParseArray("""[{ "id": 1 }, { "id": 2 }]""", json => new Sample(json));

        Assert.Equal(new[] { 1, 2 }, samples.Select(sample => sample.Id));
    }

    [Fact]
    public void AnArrayWithSomethingOtherThanObjectsBreaksTheContract()
    {
        Assert.Equal("Contract broken: expected a JSON array of objects, got: [1]",
            Broken(() => ContractObject.ParseArray("[1]", json => new Sample(json))));
    }

    [Fact]
    public void AnEmptyBodyBreaksTheContract()
    {
        Assert.Equal("Contract broken: expected a JSON array of objects, got: an empty body",
            Broken(() => ContractObject.ParseArray("", json => new Sample(json))));
    }
}
