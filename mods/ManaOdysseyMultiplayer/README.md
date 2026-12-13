# MANA Odyssey Multiplayer

This add-on routes learned and forged spells through the host. The host checks control of the caster, the learned level, the owner of a forged recipe and the original targeting conditions. It then runs Mana Odyssey's native cast order with the chosen ground cell, direction, pawn or object, line, or caster.

When you click a steerable spell while it is active, the add-on opens the original targeting picker on your game. Guests on the map can see Sun Lance and Cloud Titan follow the cast. The controlling player can use Mana Odyssey's Stop command. The host checks that the same cast is still running before moving or ending it.

It binds the MANA ODYSSEY 1.0.3, 1.0.4 and 1.0.5 Workshop assemblies. On 1.0.5 it also sends the Council trade caravan to the colony it belongs to. It requires RimWorld 1.7 with Royalty, Harmony and a Rimworld Multiplayer build that provides host actions, the player control query and snapshot apply callbacks. The guest effects and Stop command also use host fields, local components, local fields, player messages and local command callbacks. Install the add-on on the host and every guest after both mods.

From the repository root, build with `dotnet build mods/ManaOdysseyMultiplayer/Source -c Release`.

On MANA ODYSSEY 1.0.5, RimWorld 1.7.5028 rev893 and a Rimworld Multiplayer 0.54 development build, the host and a guest each cast targeted spells, forged and inscribed their own Spellforge spell and cast it. Both games kept the same mana, Council warrant, mana core stage and spellbooks. The Council letter, Grimoire, Magic Tree, Shadow Keep and Spellforge windows opened only for the player who opened them. The new Council trade caravan and the new Love and Sound magic are not tested yet.

On MANA ODYSSEY 1.0.4, RimWorld 1.7.5028 rev893 and a Rimworld Multiplayer 0.54 development build, the host and a guest used Spell Parry on themselves, aimed Mending Water at an existing pawn, and drew both endpoints of Wind Wall. Fireball and Flame Lance also passed. The host and guest each inscribed a native Spellforge recipe, kept the same spell and point balance when the save reopened, and cast the restored spell. Each author also hid, showed and deleted their spell in the native book. Delete refunded the original mage once and removed the generated spell definition on the host and both guests.

The host and a guest redirected an active Sun Lance after reopening the save. The host, original guest and late guest each used Cloud Litter to move the selected steel, and all three games saw it arrive. The late guest received both existing level-one Spellforge spells on the first connection. Both original authors cast their spells after the save reopened and both guests returned.

The host and a guest redirected Sun Lance and Cloud Titan. All three games drew each held effect at the new aim. After saving with a guest's Sun Lance still running, the host and both guests reopened without an abandoned beam or Stop command. The host used Stop on Sun Lance and Cloud Titan, and the guest used Stop on Cloud Titan after rejoining. Each click ended its cast early and cleared both guest effects.

The host and a guest each used Raise Dead on the original human corpse after reopening a save. All three games saw the same raised pawn in the caster's colony after another save and rejoin.

### Workshop Multiplayer 0.54

These checks ran on Steam's released Multiplayer 0.54 DLL with Mana Odyssey
1.0.4 and RimWorld 1.7.5028 rev893 with Royalty. Each run used three separate
colonies on the same map.

| Native action | Verified result |
| --- | --- |
| Sun Lance and Cloud Titan | Host and guest redirects were visible to both guest games. The guest's Sun Lance cleared when an active cast was saved and reopened. The controlling player's Stop ended the tested casts across all games. |
| Warden's ring | The host, original guest and originally late guest each cast Mana Shield from the exact ring without learning the spell. One charge was spent and the same balance survived save and rejoin. |
| Warden ring reload | All three roles filled their original empty ring using two Mana Crystals. The ring kept its two charges after save and rejoin. |
| Far Sight grimoire | All three roles read their original book from the native menu. The original book was consumed, no points were spent and the learned spell survived save and rejoin.  A separate native Read test raised the original Far Sight from level one to level two for all three roles, with the same result after rejoin. |
| Sanguis Blood Needle | All three roles created the summon, turned off its auto cast and aimed a manual cast. The targeting stayed on the acting player's game and all copies agreed on its cooldown. |
| Sanguis caravan | The host, original guest and originally late guest each took the same creature along with its original mage. It survived both the predeparture save and the road save, then returned to the colony map with the same mage. All three games saw the original creature return. |
| Existing Spellforge recipes | A first-time late player received the two original learned recipes with the correct owners and points. The original records survived save and rejoin. |
| Spellforge deletion | The host and original guest each deleted a previously saved recipe and got one refund. Following another save and rejoin on all three games, the refunds remained and both spells stayed gone. |

The Magic Council keeps a separate score and scheduled events for each colony.
Each payer sees the same bribe on the Council panel and the confirmation.
The host and both guests paid with their own colony silver and kept their own
score and balance after rejoining. A first-time late guest inherited no other
colony score or letter. Two guests answered an independent fine and census
after rejoining, and the Council clock directed a Warrant to the intended guest
colony. The old score and pending-census fixtures retained their original owners.

On public 0.54 the add-on uses a version-checked bridge for exact silver ownership
and the affected colony's incident context. Whole-mod coverage remains partial.
Summon map closure, additional artefact and grimoire sources, additional Council
events and answers, and optional integrations need further evidence.
