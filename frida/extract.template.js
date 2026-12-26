// Fitbit MD-key extractor hook.
// Invokes the app's OWN authenticated keys fetcher for each device encodedId and
// captures the parsed BowieKeyData(type, key, keyId). No BLE / tracker required.
// __IDS_JSON__ is replaced by 50_extract_keys.sh, and by the desktop app, with [["<encodedId>","<name>"], ...].
var IDS = __IDS_JSON__;

Java.perform(function () {
  // Capture every key the app parses from a keys.json response.
  var D = Java.use('com.fitbit.bowie.model.BowieKeyData');
  D.$init.overload('java.lang.String', 'java.lang.String', 'java.lang.String')
    .implementation = function (type, key, keyId) {
      send('KEY|' + type + '|' + keyId + '|' + key);
      return this.$init(type, key, keyId);
    };

  try {
    // oly.c = the ome singleton;  ome.b = Single<BowieApi>;  blockingGet() resolves it.
    var ome = Java.use('oly').c.value;
    var api = Java.cast(ome.b.value.blockingGet(), Java.use('com.fitbit.bowie.network.BowieApi'));
    IDS.forEach(function (d) {
      var id = d[0], name = d[1];
      send('DEV|' + id + '|' + name);
      try {
        api.fetchKey(id).blockingGet();   // fires the GAIA-authenticated fetch; keys arrive via the hook above
        send('ENDDEV|' + id);
      } catch (e) {
        send('FAIL|' + id + '|' + e);
      }
    });
  } catch (e) {
    send('ERR|' + e);
  }
  send('ALLDONE');
});
