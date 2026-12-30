# HVR Basis NDMF Hook

Runs NDMF avatar build plugins when Basis builds an avatar.

Part of the Basis Labs preset. Add it to a Basis project with the [Basis Package Manager](https://github.com/BasisVR/BasisPackageManager):

```
basispm add-git BasisVR/HVRBasisNDMF
```

## Modular Avatar

This works with [Modular Avatar](https://modular-avatar.nadena.dev/) 1.19.0 or a later 1.x version, and HVR Basis Comms 1.0.0 or later.

The supported components are converted to Vixxy controls, mesh regions and Basis constraints when the avatar is built, with no animators.
The build shows a warning for the limits marked with (!).

| Component | What works, and limits |
| --- | --- |
| Object Toggle,<br>Shape Changer,<br>Material Setter,<br>Material Swap,<br>Mesh Cutter<br>(with its Vertex Filters) | Supported. |
| Blendshape Sync | For the shapes that a Shape Changer or a Vixxy control changes, with the remap curve. Not for animations and face tracking. |
| Menu Item | Toggles, buttons (as toggles), sub-menus, and radial puppets (as sliders). Items appear in the menu where they are in the hierarchy.<br>(!) Two-axis and four-axis puppets are left out of the menu.<br>(!) A sub-menu that takes its items from another object only shows its own children. |
| Parameters | Names, internal parameters, default values, saved and synced settings of the menu items. |
| World Fixed Object | The object still turns off with the objects it was in. As with the constraint that Modular Avatar uses, it grows and shrinks with the avatar.<br>(!) Does nothing on the root of the avatar. |
| World Scale Object | Keeps a scale of 1 in the world.<br>(!) Does nothing on the root of the avatar. |
| Visible Head Accessory | Everything that touches the accessory is visible in first person, also the parts of a skinned mesh that is attached to the rest of the head as well.<br>(!) Does nothing when it is not below the head.<br>(!) Does nothing when it is moved by a jiggle rig. Put it on the first bone of the jiggle rig instead.<br>(!) Does nothing when it is below an object that moves by itself, such as one with a Basis constraint.<br>(!) Does nothing when it contains a humanoid bone, such as an eye.<br>(!) When a mesh goes from the accessory to a bone that moves by itself, the part between them is not shown correctly in first person. |
| Reactive Move | With its transition time and Fix To World.<br>(!) Can't move the root of the avatar.<br>(!) An object that is already fixed to the world when the avatar loads is placed relative to the origin of the world.<br>(!) An object that already has a Basis constraint of the same type (position, rotation or scale) keeps it, and is not moved in that way.<br>(!) Can't change the scale of an object that has a World Scale Object.<br>When a move with a transition becomes active again within its transition time after it ended, the object starts part of the way to the target, not from its original place.<br>When a transition to one target is interrupted by a transition to another one, the path between them can differ a little from Modular Avatar. |
| Merge Armature,<br>Bone Proxy,<br>Move To,<br>Replace Object,<br>Scale Adjuster,<br>Floor Adjuster,<br>Mesh Settings,<br>Remove Vertex Color,<br>Platform Filter,<br>Move Independently,<br>Outfit Root | Handled by Modular Avatar itself. |
| Convert Constraints,<br>PhysBone Blocker,<br>Global Collider,<br>Rename VRC Collision Tags,<br>MMD Layer Control,<br>Sync Parameter Sequence,<br>VRC Settings | Do nothing on Basis. |
| Merge Animator,<br>Merge Motion (Blend Tree),<br>Menu Installer,<br>Menu Install Target,<br>Menu Group | Don't exist on Basis. Modular Avatar only has these when the VRC SDK is installed. In a Basis project, they are missing scripts. |

License: see `LICENSE`. The code in `Scripts/Editor/ModularAvatar/ThirdParty/ModularAvatar` is copied from Modular Avatar, see `LICENSE-ModularAvatar.md` in that folder.
