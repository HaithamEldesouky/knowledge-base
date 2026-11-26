using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>L22: a submitted owner is stored as the canonical (trimmed, lower-case) login id.</summary>
public class L22Tests
{
    [Fact]
    public void Clean_maps_a_padded_mixed_case_owner_to_the_login_id() =>
        Assert.Equal("e.bob", OwnerRef.Clean(" E.Bob "));
}
