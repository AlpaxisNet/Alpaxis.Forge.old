namespace Alpaxis.Forge.Particles;

/// <summary>The script of the bundled jetstream effect: a flame jet from the player, aimed at the pointer.</summary>
internal static class JetstreamScript
{
	/// <summary>The script text.</summary>
	internal const string Text = @"//#CLIENTSIDE
function onCreated() {
  this.firing = true;
  buildJet();
  onTimeout();
}

function onWeaponFired() {
  this.firing = !this.firing;
  if (this.firing) {
    buildJet();
    onTimeout();
  }
  else hideimg(199);
  if (!this.firing) for (temp.i = 200; temp.i <= 207; temp.i++) findimg(temp.i).emitter.emitautomatically = false;
}

function onTimeout() {
  if (!this.firing) return;
  temp.a = getangle(mousex - (player.x + 1.5), mousey - (player.y + 1.4));
  temp.mx = player.x + 1.5 + cos(temp.a) * 1.2;
  temp.my = player.y + 1.4 - sin(temp.a) * 1.2;
  with (findimg(199)) {
    layer = 1;
    mode = 1;
    polygon = {player.x - 40, player.y - 30, player.x + 43, player.y - 30, player.x + 43, player.y + 33, player.x - 40, player.y + 33};
    red = 0.02;
    green = 0.02;
    blue = 0.07;
    alpha = 0.7;
  }
  this.aim = temp.a;
  for (temp.i = 200; temp.i <= 207; temp.i++) {
    findimg(temp.i).x = temp.mx;
    findimg(temp.i).y = temp.my;
    if (temp.i <= 205) {
      with (findimg(temp.i).emitter.particle) {
        angle = thiso.aim;
      }
    }
  }
  setTimer(0.05);
}

function buildJet() {
  jetLayer(200, ""flame_smoke.png"", 1, 3, 0.03, 1.45);
  jetLayer(201, ""fire_02_64.png"", 0, 2, 0.02, 1.15);
  jetLayer(202, ""fire_02_64.png"", 0, 3, 0.065, 1.1);
  jetLayer(203, ""fire_02_64.png"", 0, 1, 0.02, 1.05);
  jetLayer(204, ""flame_puff.png"", 0, 3, 0.02, 0.2);
  jetLayer(205, ""flame_ember.png"", 0, 2, 0.03, 1.3);
  hideimg(206);
  jetLayer(207, ""flame_ember.png"", 0, 1, 0.09, 1.6);
  for (temp.i = 200; temp.i <= 207; temp.i++) if (temp.i != 206) shape(temp.i);
}

function jetLayer(temp.id, temp.img, temp.blend, temp.count, temp.delay, temp.life) {
  with (findimg(temp.id)) {
    x = player.x + 1.5;
    y = player.y + 1.4;
    layer = temp.id == 200 ? 1 : 2;
    with (emitter) {
      removemodifiers();
      delaymin = temp.delay;
      delaymax = temp.delay;
      nrofparticles = temp.count;
      maxparticles = 500;
      firstinfront = false;
      emissionoffset = {0, 0, 0};
      with (particle) {
        image = temp.img;
        lifetime = temp.life;
        mode = temp.blend;
        speed = temp.id == 206 ? 0 : (temp.id == 207 ? 0.6 : 14);
        zoom = temp.id == 206 ? 4 : 0.3;
        alpha = temp.id == 206 ? 0.12 : 0;
        red = 1;
        green = 0.5;
        blue = 0;
      }
      emitautomatically = true;
    }
  }
}

function shape(temp.id) {
  with (findimg(temp.id).emitter) {
    removemodifiers();
    if (temp.id == 200) {
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -0.6, 0.6);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -0.6, 0.6);
      addlocalmodifier(""once"", 0, 0, ""spin"", ""add"", -2, 2);
      addlocalmodifier(""range"", 0, 1.45, ""zoom"", ""replace"", 0.3, 3.2);
      addlocalmodifier(""range"", 0, 0.7, ""red"", ""replace"", 0.3, 0);
      addlocalmodifier(""range"", 0, 0.7, ""green"", ""replace"", 0.08, 0);
      addlocalmodifier(""range"", 0, 0.7, ""alpha"", ""replace"", 0, 0.8);
      addlocalmodifier(""range"", 1.15, 1.45, ""alpha"", ""replace"", 0.8, 0);
    }
    else if (temp.id == 201) {
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -0.25, 0.25);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -0.25, 0.25);
      addlocalmodifier(""once"", 0, 0, ""rotation"", ""add"", 0, 6.28);
      addlocalmodifier(""once"", 0, 0, ""spin"", ""add"", -4, 4);
      addlocalmodifier(""range"", 0, 0.7, ""zoom"", ""replace"", 0.3, 2.2);
      addlocalmodifier(""range"", 0.7, 1.15, ""zoom"", ""replace"", 2.2, 3.2);
      addlocalmodifier(""range"", 0, 0.3, ""green"", ""replace"", 0.5, 0.2);
      addlocalmodifier(""range"", 0.3, 1.15, ""green"", ""replace"", 0.2, 0.02);
      addlocalmodifier(""range"", 0, 0.1, ""alpha"", ""replace"", 0, 0.24);
      addlocalmodifier(""range"", 0.7, 1.15, ""alpha"", ""replace"", 0.24, 0);
    }
    else if (temp.id == 202) {
      addlocalmodifier(""once"", 0, 0, ""rotation"", ""add"", 0, 6.28);
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -0.12, 0.12);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -0.12, 0.12);
      addlocalmodifier(""once"", 0, 0, ""spin"", ""add"", -6, 6);
      addlocalmodifier(""range"", 0, 1.1, ""zoom"", ""replace"", 0.25, 2.2);
      addlocalmodifier(""range"", 0, 1.1, ""green"", ""replace"", 0.65, 0.08);
      addlocalmodifier(""range"", 0, 0.1, ""alpha"", ""replace"", 0, 0.6);
      addlocalmodifier(""range"", 0.6, 1.1, ""alpha"", ""replace"", 0.6, 0);
    }
    else if (temp.id == 203) {
      addlocalmodifier(""once"", 0, 0, ""rotation"", ""add"", 0, 6.28);
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -0.3, 0.3);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -0.3, 0.3);
      addlocalmodifier(""range"", 0, 1.05, ""zoom"", ""replace"", 0.15, 1.3);
      addlocalmodifier(""range"", 0, 1.05, ""green"", ""replace"", 0.8, 0.25);
      addlocalmodifier(""range"", 0, 0.15, ""blue"", ""replace"", 0.8, 0.1);
      addlocalmodifier(""range"", 0.1, 0.25, ""alpha"", ""replace"", 0, 0.45);
      addlocalmodifier(""range"", 0.6, 1.05, ""alpha"", ""replace"", 0.45, 0);
    }
    else if (temp.id == 204) {
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -0.1, 0.1);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -0.1, 0.1);
      addlocalmodifier(""range"", 0, 0.2, ""zoom"", ""replace"", 0.3, 0.9);
      addlocalmodifier(""range"", 0, 0.2, ""red"", ""replace"", 0.05, 0.5);
      addlocalmodifier(""range"", 0, 0.2, ""green"", ""replace"", 0.25, 0.6);
      addlocalmodifier(""range"", 0, 0.2, ""blue"", ""replace"", 1, 0.8);
      addlocalmodifier(""range"", 0, 0.2, ""alpha"", ""replace"", 0.6, 0);
    }
    else if (temp.id == 207) {
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -2.5, 2.5);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -2.5, 2.5);
      addlocalmodifier(""once"", 0, 0, ""angle"", ""replace"", 0, 6.28);
      addlocalmodifier(""once"", 0, 0, ""zoom"", ""replace"", 0.2, 0.4);
      addlocalmodifier(""once"", 0, 0, ""green"", ""replace"", 0.1, 0.35);
      addlocalmodifier(""range"", 0, 0.3, ""alpha"", ""replace"", 0, 0.9);
      addlocalmodifier(""range"", 0.8, 1.6, ""alpha"", ""replace"", 0.9, 0);
    }
    else {
      addlocalmodifier(""once"", 0, 0, ""x"", ""add"", -1.4, 1.4);
      addlocalmodifier(""once"", 0, 0, ""y"", ""add"", -1.4, 1.4);
      addlocalmodifier(""once"", 0, 0, ""zoom"", ""replace"", 0.2, 0.45);
      addlocalmodifier(""range"", 0, 1.3, ""green"", ""replace"", 0.7, 0.1);
      addlocalmodifier(""range"", 0, 0.1, ""alpha"", ""replace"", 0, 1);
      addlocalmodifier(""range"", 0.5, 1.3, ""alpha"", ""replace"", 1, 0);
    }
  }
}
";
}
