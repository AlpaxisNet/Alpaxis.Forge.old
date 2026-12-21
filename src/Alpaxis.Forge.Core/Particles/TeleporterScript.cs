namespace Alpaxis.Forge.Particles;

/// <summary>The script of the bundled teleporter effect.</summary>
internal static class TeleporterScript
{
	/// <summary>The script text.</summary>
	internal const string Text = @"if (playerenters) MakeLights();
if (created) MakeLights();

function MakeLights() {
  if (!particleeffectsenabled) return;
  hideimg(30);
  with (findimg(30)) {
    x = player.x;
    y = player.y;
    layer = 2;
    red = .2;
    green = .5;
    blue = 1;
    alpha = .9;
    zoom = .4;

    emitter.delaymin = .2;
    emitter.delaymax = .2;
    emitter.nrofparticles = 1;
    emitter.emissionoffset = {-.5,0,0};
    emitter.continueafterdestroy = true;
    emitter.firstinfront = false;
    emitter.particle.lifetime = 1;
    emitter.particle.image = ""g4_particle_ring.png"";
    emitter.particle.red = 1;
    emitter.particle.green = .2;
    emitter.particle.blue = .7;
    emitter.particle.alpha = .9;
    emitter.particle.zoom = 1;
    emitter.particle.stretchy = .75;
    emitter.particle.speed = 2.5;
    emitter.particle.layer = 2;
    emitter.particle.angle = pi / 2;

//    emitter.addlocalmodifier(""once"", 0, 0, ""x"", ""replace"", x-2.5-1.5, x-2.5+.5);
//    emitter.addlocalmodifier(""once"", 0, 0, ""y"", ""replace"", y-2.5-.5, y-2.5+1);
//    emitter.addlocalmodifier(""once"", 0, 0, ""zoom"", ""replace"", .1, .2);
//    emitter.addlocalmodifier(""once"", 0, 0, ""speed"", ""replace"", .8, 3.3);
    emitter.addlocalmodifier(""range"", .6, 1, ""alpha"", ""replace"", .9, .1);
  }
  hideimg(31);
  with (findimg(31)) {
    x = player.x;
    y = player.y;
    layer = 3;
    red = .2;
    green = .5;
    blue = 1;
    alpha = .9;
    zoom = .4;

    emitter.delaymin = .1;
    emitter.delaymax = .25;
    emitter.nrofparticles = 1;
    emitter.emissionoffset = {2.5,2.5,0};
    emitter.continueafterdestroy = true;
    emitter.firstinfront = false;
    emitter.particle.lifetime = .6;
    emitter.particle.image = ""g4_particle_bluex.png"";
    emitter.particle.red = .6;
    emitter.particle.green = .8;
    emitter.particle.blue = 1;
    emitter.particle.alpha = .9;
    emitter.particle.zoom = 1;
    emitter.particle.stretchy = .5;
    emitter.particle.speed = 3;
    emitter.particle.layer = 3;
    emitter.particle.angle = pi / 2;

    emitter.addlocalmodifier(""once"", 0, 0, ""x"", ""replace"", x-2, x+1);
    emitter.addlocalmodifier(""once"", 0, 0, ""y"", ""replace"", y-2.5, y-2.5+3);
    emitter.addlocalmodifier(""once"", 0, 0, ""speed"", ""replace"", .2, 1);
    emitter.addlocalmodifier(""range"", 0, .3, ""alpha"", ""replace"", .2, .7);
    emitter.addlocalmodifier(""range"", .3, .6, ""alpha"", ""replace"", .7, .2);
  }
}
";
}
