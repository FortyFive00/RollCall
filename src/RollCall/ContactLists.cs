using FFXIVClientStructs.FFXIV.Client.UI.Info;
using RollCall.Core;

namespace RollCall;

/// <summary>Loads the friend list and the own free company's members the way their windows do. Game thread only.</summary>
public sealed unsafe class ContactLists(GameNames names) : IContactLists
{
    /// <summary>The game clears this byte when it asks for a list and sets it once the last page is in. Not named in ClientStructs yet.</summary>
    private const int CompleteOffset = 0xC8;

    private bool friendsRequested;
    private bool companyRequested;

    public bool ContactsArrived => (!friendsRequested || IsComplete(Friends)) && (!companyRequested || IsComplete(Company));

    private static InfoProxyCommonList* Friends => (InfoProxyCommonList*)InfoProxyFriendList.Instance();
    private static InfoProxyCommonList* Company => (InfoProxyCommonList*)InfoProxyFreeCompanyMember.Instance();

    public void RequestContacts()
    {
        var friends = InfoProxyFriendList.Instance();
        friendsRequested = friends != null && friends->RequestData();

        // The member list has to know whose members to load. The free company window sets that when it opens.
        var company = InfoProxyFreeCompany.Instance();
        var members = InfoProxyFreeCompanyMember.Instance();
        companyRequested = false;
        if (company == null || members == null || company->Id == 0)
            return;
        if (members->FreeCompanyId == 0)
            members->FreeCompanyId = company->Id;
        // Another company's members are being looked at in the game: leave that window alone.
        companyRequested = members->FreeCompanyId == company->Id && members->RequestData();
    }

    public List<PlayerInfo> ReadContacts()
    {
        var people = new List<PlayerInfo>();
        if (friendsRequested && IsComplete(Friends))
            people.AddRange(names.DescribeAll(Friends));
        if (companyRequested && IsComplete(Company))
            people.AddRange(names.DescribeAll(Company));
        return people;
    }

    private static bool IsComplete(InfoProxyCommonList* list) => list != null && *((byte*)list + CompleteOffset) != 0;
}
