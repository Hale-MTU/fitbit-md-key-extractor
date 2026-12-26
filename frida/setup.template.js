// Has the app's OWN sync client send what a tracker has for the vendor's servers, and says where
// the answer was put. The app signs the request in and unpacks the answer; nothing here reads either.
// __REQUEST_B64__, __NAME__ and __DRY_RUN__ are filled in by 60_answer_setup.sh, and by the desktop app.
var REQUEST = '__REQUEST_B64__';
var NAME = '__NAME__';
var DRY_RUN = __DRY_RUN__;

// An enum's constant by its name: its field's own name is obfuscated.
function constant(type, name) {
  var found = Java.use(type).values().filter(function (one) { return one.name() === name; });
  if (found.length !== 1) throw new Error(type + ' has no ' + name);
  return found[0];
}

Java.perform(function () {
  try {
    // qui.O() = the app's sync client (sfn, made as sfg). d(request, trigger, name, kind, event) sends
    // the request to devices/client/tracker/data/sync, and returns an aivy whose c is the answer's file.
    var client = Java.cast(Java.use('qui').O(), Java.use('sfg'));
    var trigger = constant('sfl', 'USER');
    var kind = constant('sfm', 'REGULAR_SYNC');
    var sync = client.d.overload('[B', 'sfl', 'java.lang.String', 'sfm',
      'com.fitbit.goldengate.protobuf.SyncRequestOuterClass$SyncRequest');
    var bytes = Java.use('java.util.Base64').getDecoder().decode(REQUEST);
    send('READY|' + bytes.length);
    if (!DRY_RUN) {
      var answer = Java.cast(sync.call(client, bytes, trigger, NAME, kind, null), Java.use('aivy'));
      var file = Java.cast(answer.c.value, Java.use('java.net.URI'));
      send('ANSWER|' + file.getPath() + '|' + Java.use('java.io.File').$new(file.getPath()).length());
    }
  } catch (e) {
    send('ERR|' + e);
  }
  send('ALLDONE');
});
