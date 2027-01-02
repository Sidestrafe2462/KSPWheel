# Changelog

## Unreleased (based on KSPWheel Continued 0.17.4.3)

### Track customization
New **Show Track Customization** toggle for tracks in the editor, which contains:
- **Scale and Width**, moved here from the wheel controls.
- **Length**: moves the sprockets further apart. The belt, frame, and colliders follow, and the wheels keep their size.
- **Road wheels**: number, spacing, offset (forwards and backwards), and drop (height below the sprockets). Each added wheel has its own suspension and ground contact.
- **Adjust Sprockets**: height and size of the front and rear sprocket, and a toggle for each to use the model of a road wheel instead.
- **Return rollers**: small wheels under the upper part of the belt. Number, size, spacing, offset, drop, and angle can be changed.
- **Return roller axles**: a thinner copy of the roller that connects it to the frame, with size and offset. On by default when return rollers are used.
- **Frame**: hides the frame of the track. Its collider is kept.
- **Disable Customization Limits**: extends the range of the sliders by 10 times in both directions. Turning it off again leaves the track as it is.

The belt is reshaped to fit the wheels, sprockets, and rollers.

These have to be enabled for each part in its config, except for scale and width. See `GameData/KSPWheel/Examples/CustomTrackExample.cfg`, which adds an example part if Kerbal Foundries is installed and lists all of the settings.

### Steering and brakes (tracks)
- **Steering Brake**: the inside track is slowed by its motor instead of the normal brakes, limited to what it can hold without sliding. The strength and the speed above which it fades can be changed.
- **Regenerative steering**: power from slowing the inside tracks is passed to the outside tracks (`steerRegen` in the part config).
- **Steer Releases Brakes**: releases the brakes while steering at low speed, so that a vessel can turn with its brakes on.
- Steering outranks the throttle at very low speed, so tracks can turn on the spot at full throttle.

### Wheels
- **Apply Force To**: Automatic, Track (Wheel for other parts), or Parent. Forces always went to the parent part, if there was one, which made large tracks lean and float when they were much heavier than that part. Automatic uses the heavier of the two.
- Right-click menu of tracks reordered: wheel controls first, then track customization, with the surface direction, rotation display, and motor readouts last.

### Settings
- New `GameData/KSPWheel/settings.cfg` with all of the settings. It applies to all saves, and is re-read on every scene change.
- The KSPWheel section of the difficulty menu shows these settings, and saves changes to the file.
- `powerConversion` moved to `settings.cfg`. `KSPWheelConfig.cfg` is no longer used, and can be deleted.
- All default values are the same as before.

### Fixes
- The mass and cost of scaled parts ignored their scaling settings, and always used a power of 3.
- The EC use of scaled motors ignored the motor power scaling setting.
- The rolling resistance scaling setting had no effect.
- The cost and mass shown in the editor were not updated after changing the scale.
- Motors with a torque curve above 1 could get brake torque in the wrong direction while steering.

### Performance
Measured with 100 default tracks, outside of the game:
- About 60% fewer calls to the engine per physics tick, and 40% fewer per frame.
- The first physics tick after loading takes 1.3 ms instead of 9.3 ms.
- Half as many dust emitters on land. Those for water are only created once a wheel touches water.
- The check that keeps parked vessels from being anchored too early no longer searches all parts of every vessel each physics tick. With 1,000 parts, this saves 0.2 to 0.7 ms per tick.
- No changes to how wheels drive.

### Known issues
- Regenerative steering does not increase the EC use of the track that receives the power.
- `slipDamageMultiplier` has no effect, as slip damage is disabled in the code.

---

## WheelPowerShare (separate mod)

- First version. Splits limited EC between all wheel motors of a vessel, so that the last ones no longer get only what is left.
- Works with stock wheels, and with KSPWheel wheels and tracks. Does not need KSPWheel.
- **Share EC**: a part set to Priority takes what it needs before those that share.
- **EC Share Weight**: 0.1 to 5. Parts with a higher weight get a larger percentage of what they need.
- Can be turned off completely in its `settings.cfg`.
- Faster on vessels with many motors: 0.03 ms instead of 0.06 to 0.13 ms per physics tick with 100 tracks.
