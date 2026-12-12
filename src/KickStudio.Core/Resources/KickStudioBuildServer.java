import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.InputStreamReader;
import java.io.PrintStream;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.net.URL;
import java.net.URLClassLoader;
import java.nio.charset.StandardCharsets;

/**
 * Keeps one JVM running so KickStudio can assemble without paying JVM start-up on every build.
 *
 * Usage: java -cp kickstudio-buildserver.jar KickStudioBuildServer path/to/KickAss.jar
 *
 * Protocol (UTF-8, one item per line):
 *   request:  a line with the argument count N, then N lines, one Kick Assembler argument each
 *   response: "@@KS-OUTPUT <byteCount>", then that many bytes of captured output,
 *             then a line "@@KS-EXIT <code>"
 *
 * Each request gets a fresh class loader for KickAss.jar, so no assembler state leaks between
 * builds; the JVM itself, the JIT and the file cache stay warm.
 */
public final class KickStudioBuildServer {
    private KickStudioBuildServer() {
    }

    public static void main(String[] args) throws Exception {
        if (args.length != 1) {
            System.err.println("usage: KickStudioBuildServer <KickAss.jar>");
            System.exit(2);
        }

        URL jar = new File(args[0]).toURI().toURL();
        PrintStream realOut = new PrintStream(System.out, true, "UTF-8");
        PrintStream realErr = System.err;
        BufferedReader in = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
        realOut.println("@@KS-READY");

        String countLine;
        while ((countLine = in.readLine()) != null) {
            int count = Integer.parseInt(countLine.trim());
            String[] kickArgs = new String[count];
            for (int i = 0; i < count; i++) {
                kickArgs[i] = in.readLine();
            }

            ByteArrayOutputStream captured = new ByteArrayOutputStream();
            PrintStream capture = new PrintStream(captured, true, "UTF-8");
            int exit;
            System.setOut(capture);
            System.setErr(capture);
            try (URLClassLoader loader = new URLClassLoader(new URL[] {jar}, KickStudioBuildServer.class.getClassLoader().getParent())) {
                Class<?> kick = Class.forName("kickass.KickAssembler", true, loader);
                Method main2 = kick.getMethod("main2", String[].class);
                Object result = main2.invoke(null, (Object) kickArgs);
                exit = result instanceof Integer ? (Integer) result : 0;
            } catch (InvocationTargetException e) {
                e.getCause().printStackTrace(capture);
                exit = 1;
            } catch (ReflectiveOperationException | RuntimeException e) {
                e.printStackTrace(capture);
                exit = 3;
            } finally {
                capture.flush();
                System.setOut(realOut);
                System.setErr(realErr);
            }

            byte[] bytes = captured.toByteArray();
            realOut.println("@@KS-OUTPUT " + bytes.length);
            realOut.write(bytes, 0, bytes.length);
            realOut.println();
            realOut.println("@@KS-EXIT " + exit);
            realOut.flush();
        }
    }
}
