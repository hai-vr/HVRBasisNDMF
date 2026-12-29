# HVR Basis NDMF Hook

Runs NDMF avatar build plugins when Basis builds an avatar.

Part of the Basis Labs preset. Add it to a Basis project with the [Basis Package Manager](https://github.com/BasisVR/BasisPackageManager):

```
basispm add-git BasisVR/HVRBasisNDMF
```

## Modular Avatar

With [Modular Avatar](https://modular-avatar.nadena.dev/) 1.19.0 or a later 1.x version, and HVR Basis Comms 1.0.0 or later, these components work on Basis avatars. They are
converted to Vixxy controls, mesh regions and Basis constraints when the avatar is built, with no animators:

- Object Toggle, Shape Changer, Material Setter, Material Swap, Mesh Cutter, and Blendshape Sync for the shapes that a Shape Changer sets.
- Menu Item: toggles, buttons (as toggles), sub-menus, and radial puppets (as sliders).
- Parameters: names, internal parameters, default values, saved and synced settings of the menu items.
- World Fixed Object. The object still turns off with the objects it was in. As with the constraint that Modular Avatar uses, it grows and shrinks with the avatar.
- World Scale Object, which keeps a scale of 1 in the world.
- Visible Head Accessory. Skinned meshes that are attached to both the accessory and the rest of the head are split where they meet.
- Reactive Move, with its transition time and Fix To World.

Not supported: two-axis and four-axis puppets are left out of the menu. The build shows a warning for these.

A Visible Head Accessory does nothing, and the build shows a warning, when:

- It is not below the head.
- It is moved by a jiggle rig. Put it on the first bone of the jiggle rig instead.
- It is below an object that moves by itself, such as one with a Basis constraint.
- It contains a humanoid bone, such as an eye.

Limits of Reactive Move:

- An object that is already fixed to the world when the avatar loads is placed relative to the origin of the world. The build shows a warning.
- An object that already has a Basis constraint of the same type (position, rotation or scale) keeps it, and is not moved in that way. The build shows a warning.
- When a move with a transition becomes active again within its transition time after it ended, the object starts part of the way to the target, not from its original place.
- When a transition to one target is interrupted by a transition to another one, the path between them can differ a little from Modular Avatar.

License: see `LICENSE`. The code in `Scripts/Editor/ModularAvatar/ThirdParty/ModularAvatar` is copied from Modular Avatar, see `LICENSE-ModularAvatar.md` in that folder.
